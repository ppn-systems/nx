// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Deleting files of customer conversations.</summary>
public sealed partial class FileDeletionIntegrationTests
{
    private const short In = 1;
    private const short Out = 2;
    private const short DeliveryNone = 0;
    private const short Waiting = 1;
    private const short Delivered = 2;

    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData(StorageObjectPurpose.OmniMedia, false)]
    [InlineData(StorageObjectPurpose.ChatAttachment, true)]
    public async Task ACustomerFileGoes_TheMessageKeepsItsTextAndObject_AndIsPushed(StorageObjectPurpose purpose, bool sentByAnAgent)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid file = await this.ObjectAsync(organization, null, purpose).ConfigureAwait(true);
        MemberId? sender = sentByAnAgent ? organization.Members[1] : null;
        Guid message = await this.CustomerMessageAsync(
            organization, place, file, direction: sentByAnAgent ? Out : In, sender: sender).ConfigureAwait(true);
        long before = await this.ChangeAsync(organization, place).ConfigureAwait(true);
        RequestContext caller = Caller(organization);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(caller, [file], withCopies: false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
        Assert.Equal((Size, false), (outcome.FreedBytes, outcome.KeptElsewhere));
        object?[] row = Assert.Single(await _db.AdminRowsAsync(
            "SELECT body, attachment_object_id, attachment_removed_by FROM omni_message WHERE id = $1", message).ConfigureAwait(true));
        Assert.Equal(("words beside the file", file, caller.MemberId.Value), ((string)row[0]!, (Guid)row[1]!, (Guid)row[2]!));
        Assert.Equal((int)StorageObjectStatus.Recalled, await this.StatusAsync(file).ConfigureAwait(true));
        Assert.True(await this.ChangeAsync(organization, place).ConfigureAwait(true) > before);

        object?[] audit = Assert.Single(await this.AuditAsync(organization).ConfigureAwait(true));
        Assert.Equal(sender?.Value, audit[1] is Guid target ? target : null);
        using JsonDocument detail = JsonDocument.Parse((string)audit[3]!);
        Assert.Equal(
            ["messageId", "objectId", "roomId", "sizeBytes"],
            detail.RootElement.EnumerateObject().Select(static p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(place.Id, detail.RootElement.GetProperty("roomId").GetGuid());

        ChannelMessageRecord pushed = Assert.Single(_channelPushes.Messages).Message;
        Assert.Equal((message, RemovedFileKind.File, "words beside the file"), (pushed.Id, pushed.RemovedFile, pushed.Body));
        Assert.Equal(file, pushed.AttachmentObjectId);
        Assert.Equal((string.Empty, string.Empty, 0L), (pushed.AttachmentFileName, pushed.AttachmentContentType, pushed.AttachmentSizeBytes));
        Assert.Equal([organization.Id], _forgotten);
    }

    [Fact]
    public async Task OtherOrganizations_MissingRights_ARoomHolder_AndUnseenFilesDeleteNothing()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Organization other = await this.SeedAsync().ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Conversation elsewhere = await this.ConversationAsync(other).ConfigureAwait(true);
        Guid mine = await this.ReceivedFileAsync(organization, place).ConfigureAwait(true);
        Guid theirs = await this.ReceivedFileAsync(other, elsewhere).ConfigureAwait(true);
        Guid recalled = await this.ReceivedFileAsync(organization, place).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE omni_message SET recalled_at = now() WHERE attachment_object_id = '{recalled}'").ConfigureAwait(true);
        Sent inRoom = await this.SendFileAsync(organization, await this.ChannelAsync(organization).ConfigureAwait(true), organization.Members[1]).ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(organization, place, inRoom.Object).ConfigureAwait(true);
        FileDeletionService service = this.Service();

        FileDeletionOutcome without = await service
            .DeleteAsync(Caller(organization, nodes: [Permissions.ComplianceFileRead]), [mine], withCopies: false)
            .ConfigureAwait(true);
        FileDeletionOutcome outcome = await service
            .DeleteAsync(Caller(organization), [theirs, recalled, inRoom.Object], withCopies: true)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, without.Status);
        Assert.Equal([OpStatus.NotFound, OpStatus.NotFound, OpStatus.Forbidden], outcome.Items.Select(static i => i.Status));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_removed_at IS NOT NULL").ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(other).ConfigureAwait(true));
        Assert.Empty(_channelPushes.Messages);
    }

    // The caller's role has the priority of an administrator (200).
    [Theory]
    [InlineData("member", OpStatus.Ok)]
    [InlineData("owner", OpStatus.Forbidden)]
    public async Task AnAgentsFile_NeedsAStrictlyLowerRank_ACustomersFileNone(string senderRole, OpStatus expected)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[1], senderRole).ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid agents = await this.ObjectAsync(organization, null, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(organization, place, agents, direction: Out, sender: organization.Members[1]).ConfigureAwait(true);
        Guid customers = await this.ReceivedFileAsync(organization, place).ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service()
            .DeleteAsync(Caller(organization), [agents], withCopies: false)
            .ConfigureAwait(true);
        // A caller of the lowest rank there is.
        FileDeletionOutcome low = await this.Service()
            .DeleteAsync(Caller(organization, priority: 1), [customers], withCopies: false)
            .ConfigureAwait(true);

        Assert.Equal(expected, Assert.Single(outcome.Items).Status);
        Assert.Equal(OpStatus.Ok, Assert.Single(low.Items).Status);
    }

    [Fact]
    public async Task ARecalledHolderOfAHigherRank_RefusesTheDeletion()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[1], "owner").ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[2], "member").ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid file = await this.ObjectAsync(organization, null, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        Guid recalled = await this.CustomerMessageAsync(organization, place, file, direction: Out, sender: organization.Members[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE omni_message SET recalled_at = now() WHERE id = '{recalled}'").ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(organization, place, file, direction: Out, sender: organization.Members[2]).ConfigureAwait(true);
        RequestContext caller = Caller(organization);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(caller, [file], withCopies: false).ConfigureAwait(true);
        // The store checks for itself, under its locks.
        CustomerFileRemovalResult stored = await new PostgresFileDeletionStore(_db.Runtime).RemoveFromConversationsAsync(
            organization.Id,
            new CustomerFileRemoval(file, new HashSet<Guid> { organization.Members[2].Value }, caller.MemberId, _db.Now),
            static (_, _) => throw new InvalidOperationException()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, Assert.Single(outcome.Items).Status);
        Assert.Equal(FileRemovalStatus.NotAllowed, stored.Status);
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(file).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_removed_at IS NOT NULL").ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("waiting", OpStatus.Unavailable)]
    [InlineData("quick", OpStatus.Forbidden)]
    [InlineData("hold", OpStatus.Conflict)]
    public async Task AWaitingSend_AQuickReply_AndAnOrganizationHoldRefuse(string what, OpStatus expected)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid file = await this.ObjectAsync(organization, null, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(
            organization, place, file, direction: Out, sender: organization.Members[1],
            delivery: what == "waiting" ? Waiting : Delivered).ConfigureAwait(true);
        if (what != "waiting")
        {
            await _db.ExecAdminAsync(what == "quick" ? QuickReply(organization, file) : Hold("organization", organization, default)).ConfigureAwait(true);
        }

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [file], withCopies: false).ConfigureAwait(true);

        Assert.Equal(expected, Assert.Single(outcome.Items).Status);
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(file).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_removed_at IS NOT NULL").ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task OneObjectInTwoConversations_AndARecalledHolder_AreAllMarked_AndThePurgeTakesTheObject()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Conversation first = await this.ConversationAsync(organization).ConfigureAwait(true);
        Conversation second = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid file = await this.ObjectAsync(organization, null, StorageObjectPurpose.OmniMedia, key: "customer-key").ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(organization, first, file).ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(organization, second, file).ConfigureAwait(true);
        Guid recalled = await this.CustomerMessageAsync(organization, second, file).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE omni_message SET recalled_at = now() WHERE id = '{recalled}'").ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [file], withCopies: false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
        Assert.Equal(3L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_removed_at IS NOT NULL").ConfigureAwait(true));
        Assert.Equal(3, (await this.AuditAsync(organization).ConfigureAwait(true)).Count);
        Assert.Equal(RemovedFileKind.None, _channelPushes.Messages.Single(m => m.Message.Id == recalled).Message.RemovedFile);

        FakeStoredObjectClient blobs = new();
        await this.PurgeAsync(organization, blobs, _db.Now.AddHours(2)).ConfigureAwait(true);

        Assert.Equal(["customer-key"], blobs.DeletedKeys);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM storage_object WHERE id = $1", file).ConfigureAwait(true));
        Assert.Equal(3L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_object_id = $1", file).ConfigureAwait(true));
    }

    [Fact]
    public async Task RepeatedAndSimultaneousRequestsForACustomerFileWriteOneAuditRow()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid file = await this.ReceivedFileAsync(organization, await this.ConversationAsync(organization).ConfigureAwait(true)).ConfigureAwait(true);
        FileDeletionService service = this.Service(TimeProvider.System);

        FileDeletionOutcome[] outcomes = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => service.DeleteAsync(Caller(organization), [file], withCopies: false))).ConfigureAwait(true);

        OpStatus[] statuses = [.. outcomes.Select(static o => Assert.Single(o.Items).Status)];
        Assert.Equal((1, 7), (statuses.Count(static s => s == OpStatus.Ok), statuses.Count(static s => s == OpStatus.NotFound)));
        _ = Assert.Single(await this.AuditAsync(organization).ConfigureAwait(true));
        _ = Assert.Single(_channelPushes.Messages);
    }

    [Fact]
    public async Task AReadThatFailsAfterTheCommit_StillAnswersDeleted()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid file = await this.ReceivedFileAsync(organization, await this.ConversationAsync(organization).ConfigureAwait(true)).ConfigureAwait(true);
        NpgsqlDataSource closed = PostgresDataSourceFactory.Create(_db.RuntimeConnectionString);
        await closed.DisposeAsync().ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service(channelMessages: new PostgresChannelMessageStore(closed))
            .DeleteAsync(Caller(organization), [file], withCopies: false)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
        Assert.Empty(_channelPushes.Messages);
    }

    // The send holds the object, and is held at the contact row, when the deletion starts.
    [Fact]
    public async Task ASendOfTheSameObjectThatIsStoredWhileTheDeletionRuns_RefusesTheDeletion()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid file = await this.ObjectAsync(organization, null, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(organization, place, file, direction: Out, sender: organization.Members[1]).ConfigureAwait(true);

        (FileDeletionOutcome outcome, AppendOutboundResult? sent) = await this.WhileLockedAsync(
            $"SELECT 1 FROM omni_contact WHERE id = '{place.Contact}' FOR UPDATE",
            async release =>
            {
                Task<AppendOutboundResult?> send = this.SendAsync(organization, place, file, quoted: null);
                await this.WaitForLocksAsync(1).ConfigureAwait(false);
                Task<FileDeletionOutcome> deleting = this.Service(TimeProvider.System).DeleteAsync(Caller(organization), [file], withCopies: false);
                await this.WaitForLocksAsync(2).ConfigureAwait(false);
                await release().ConfigureAwait(false);
                return (await deleting.WaitAsync(s_bound).ConfigureAwait(false), await send.WaitAsync(s_bound).ConfigureAwait(false));
            }).ConfigureAwait(true);

        Assert.True(sent!.Value.Created);
        Assert.Equal(OpStatus.Unavailable, Assert.Single(outcome.Items).Status);
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(file).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_removed_at IS NOT NULL").ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
    }

    // The deletion holds the object and the messages, and is held at its audit row, when the send starts.
    [Fact]
    public async Task ASendOfTheSameObjectAfterTheDeletionTookIt_IsRefused()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid file = await this.ReceivedFileAsync(organization, place).ConfigureAwait(true);

        (FileDeletionOutcome outcome, AppendOutboundResult? sent) = await this.WhileLockedAsync(
            "LOCK TABLE audit_log IN EXCLUSIVE MODE",
            async release =>
            {
                Task<FileDeletionOutcome> deleting = this.Service(TimeProvider.System).DeleteAsync(Caller(organization), [file], withCopies: false);
                await this.WaitForLocksAsync(1).ConfigureAwait(false);
                Task<AppendOutboundResult?> send = this.SendAsync(organization, place, file, quoted: null);
                await this.WaitForLocksAsync(2).ConfigureAwait(false);
                await release().ConfigureAwait(false);
                return (await deleting.WaitAsync(s_bound).ConfigureAwait(false), await send.WaitAsync(s_bound).ConfigureAwait(false));
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
        Assert.True(sent!.Value.AttachmentUnavailable);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_object_id = $1", file).ConfigureAwait(true));
    }

    // A quote takes a key share of the quoted row, which the lock of the deletion must let through.
    [Fact]
    public async Task ASendThatQuotesThePicture_DoesNotWaitForTheDeletion()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Conversation place = await this.ConversationAsync(organization).ConfigureAwait(true);
        Guid file = await this.ObjectAsync(organization, null, StorageObjectPurpose.OmniMedia).ConfigureAwait(true);
        Guid picture = await this.CustomerMessageAsync(organization, place, file).ConfigureAwait(true);

        (FileDeletionOutcome outcome, AppendOutboundResult? sent) = await this.WhileLockedAsync(
            "LOCK TABLE audit_log IN EXCLUSIVE MODE",
            async release =>
            {
                Task<FileDeletionOutcome> deleting = this.Service(TimeProvider.System).DeleteAsync(Caller(organization), [file], withCopies: false);
                await this.WaitForLocksAsync(1).ConfigureAwait(false);
                AppendOutboundResult? quoting = await this.SendAsync(organization, place, attachment: null, quoted: picture)
                    .WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
                await release().ConfigureAwait(false);
                return (await deleting.WaitAsync(s_bound).ConfigureAwait(false), quoting);
            }).ConfigureAwait(true);

        Assert.True(sent!.Value.Created);
        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
    }

    // The quick reply is stored as its store does it, under a share lock of the object, and commits while the deletion waits.
    [Fact]
    public async Task AQuickReplySavedWhileTheDeletionRuns_RefusesIt()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid file = await this.ObjectAsync(organization, null, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        _ = await this.CustomerMessageAsync(
            organization, await this.ConversationAsync(organization).ConfigureAwait(true), file, direction: Out, sender: organization.Members[1]).ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.WhileLockedAsync(
            $"SELECT id FROM storage_object WHERE id = '{file}' FOR SHARE; {QuickReply(organization, file)}",
            async release =>
            {
                Task<FileDeletionOutcome> deleting = this.Service(TimeProvider.System).DeleteAsync(Caller(organization), [file], withCopies: false);
                await this.WaitForLocksAsync(1).ConfigureAwait(false);
                await release().ConfigureAwait(false);
                return await deleting.WaitAsync(s_bound).ConfigureAwait(false);
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, Assert.Single(outcome.Items).Status);
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(file).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM omni_message WHERE attachment_removed_at IS NOT NULL").ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
    }

    private static string QuickReply(Organization organization, Guid file)
        => string.Create(CultureInfo.InvariantCulture, $"""
            INSERT INTO omni_quick_reply (organization_id, id, scope, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, created_at, updated_at, updated_by)
            VALUES ('{organization.Id.Value}', gen_random_uuid(), 1, 'hi', 'Greeting', 'words', ARRAY['{file}'::uuid], false, 0, now(), now(), '{organization.Members[0].Value}')
            """);

    // Runs the body while another transaction holds what the statement locks; the release commits that transaction.
    private async Task<T> WhileLockedAsync<T>(string lockSql, Func<Func<Task>, Task<T>> body)
    {
        NpgsqlConnection connection = await _db.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                using NpgsqlCommand hold = new(lockSql, connection, transaction);
                _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(false);
                return await body(() => transaction.CommitAsync()).ConfigureAwait(false);
            }
        }
    }

    // Fails when the writers do not meet: a race that never happened proves nothing.
    private async Task WaitForLocksAsync(int waiters)
    {
        for (int i = 0; i < 250; i++)
        {
            if (await _db.AdminScalarAsync<long>(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ConfigureAwait(false) >= waiters)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        }

        Assert.Fail($"Fewer than {waiters} statements are waiting for a lock.");
    }

    private Task<AppendOutboundResult?> SendAsync(Organization organization, Conversation place, Guid? attachment, Guid? quoted)
        => new PostgresOutboundMessageStore(_db.Runtime, _db.Time).AppendOutboundMessageAsync(
            organization.Id,
            place.Id,
            Guid.CreateVersion7(),
            organization.Members[1],
            "words",
            attachment is { } file ? new ChannelAttachment(file, "invented.pdf", "application/pdf", Size) : null,
            quoted,
            splitCaption: false,
            []);

    private async Task<Conversation> ConversationAsync(Organization organization)
    {
        Guid account = Guid.CreateVersion7();
        Conversation place = new(Guid.CreateVersion7(), Guid.CreateVersion7());
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id)
              VALUES ('{organization.Id.Value}', '{account}', 1, 'Page', 2, '{organization.Members[0].Value}');
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{organization.Id.Value}', '{place.Contact}', 'Invented Customer');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind)
              VALUES ('{organization.Id.Value}', '{place.Id}', '{account}', '{place.Contact}', '{place.Id:N}', 1, {(int)ChannelConversationKind.Direct});
            """).ConfigureAwait(false);
        return place;
    }

    private async Task<Guid> CustomerMessageAsync(
        Organization organization,
        Conversation place,
        Guid file,
        short direction = In,
        MemberId? sender = null,
        short? delivery = null)
    {
        Guid id = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            string.Create(CultureInfo.InvariantCulture, $"""
                WITH c AS (UPDATE omni_conversation SET last_seq = last_seq + 1 WHERE id = '{place.Id}' RETURNING last_seq)
                INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, sender_member_id, body, attachment_object_id,
                    attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state)
                SELECT '{organization.Id.Value}', '{place.Id}', last_seq, '{id}', {direction}, {(sender is { } m ? $"'{m.Value}'" : "NULL")}, 'words beside the file', '{file}',
                    'invented.pdf', 'application/pdf', {Size}, {delivery ?? (direction == Out ? Delivered : DeliveryNone)}
                FROM c
                """)).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> ReceivedFileAsync(Organization organization, Conversation place)
    {
        Guid file = await this.ObjectAsync(organization, null, StorageObjectPurpose.OmniMedia).ConfigureAwait(false);
        _ = await this.CustomerMessageAsync(organization, place, file).ConfigureAwait(false);
        return file;
    }

    private Task<long> ChangeAsync(Organization organization, Conversation place)
        => _db.AdminScalarAsync<long>(
            "SELECT max(mod_seq) FROM omni_message_change WHERE organization_id = $1 AND conversation_id = $2", organization.Id.Value, place.Id);

    private sealed record Conversation(Guid Id, Guid Contact);
}
