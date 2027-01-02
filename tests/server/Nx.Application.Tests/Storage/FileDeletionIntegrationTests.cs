// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Chat.Messages;
using Nx.Application.Identity.Roles;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Retention;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Retention;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Deleting files of chat messages over PostgreSQL: what goes, what stays, who may, and what is written and pushed.</summary>
[Trait("Category", "Integration")]
public sealed partial class FileDeletionIntegrationTests : IAsyncLifetime
{
    private const long Size = 10;

    private readonly RecordingPushes _pushes = new();
    private readonly List<OrganizationId> _forgotten = [];
    private readonly RecordingOmnichannelRealtimeNotifier _channelPushes = new();

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Theory]
    [InlineData(RoomKind.PublicChannel, false)]
    [InlineData(RoomKind.PrivateChannel, false)]
    [InlineData(RoomKind.Direct, false)]
    [InlineData(RoomKind.PublicChannel, true)]
    public async Task TheFileGoes_AndTheMessageKeepsEverythingElse(RoomKind kind, bool archived)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        MemberId sender = organization.Members[1];
        MemberId reader = organization.Members[2];
        RoomId room = kind == RoomKind.Direct
            ? await _db.OpenDirectAsync(organization.Id, sender, reader).ConfigureAwait(true)
            : await _db.CreateChannelAsync(organization.Id, kind, organization.Members[0], organization.Members).ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, room, sender).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"""
            UPDATE message SET edited_at = '2026-12-01T00:00:00Z' WHERE id = '{sent.Message}';
            INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at)
              VALUES ('{organization.Id.Value}', '{room.Value}', '{sent.Message}', '{reader.Value}', '+1', now());
            INSERT INTO message_hidden (organization_id, member_id, room_id, message_id, hidden_at)
              VALUES ('{organization.Id.Value}', '{reader.Value}', '{room.Value}', '{sent.Message}', now());
            """).ConfigureAwait(true);
        if (archived)
        {
            await _db.ExecAdminAsync($"UPDATE room SET archived_at = now() WHERE id = '{room.Value}'").ConfigureAwait(true);
        }

        const string Kept = "SELECT body, edited_at, seq, mod_seq FROM message WHERE id = $1";
        object?[] before = (await _db.AdminRowsAsync(Kept, sent.Message).ConfigureAwait(true))[0];
        FileDeletionService service = this.Service();
        RequestContext caller = Caller(organization);

        FileDeletionOutcome outcome = await service.DeleteAsync(caller, [sent.Object], withCopies: false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
        Assert.Equal((0, Size, false), (outcome.CopiesDeleted, outcome.FreedBytes, outcome.KeptElsewhere));
        object?[] after = (await _db.AdminRowsAsync(Kept, sent.Message).ConfigureAwait(true))[0];
        Assert.Equal((before[0], before[1], before[2]), (after[0], after[1], after[2]));
        Assert.True((long)after[3]! > (long)before[3]!);
        Assert.Equal(caller.MemberId.Value, await _db.AdminScalarAsync<Guid>("SELECT attachment_removed_by FROM message WHERE id = $1", sent.Message).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", sent.Message).ConfigureAwait(true));
        Assert.Equal((int)StorageObjectStatus.Recalled, await this.StatusAsync(sent.Object).ConfigureAwait(true));

        object?[] audit = Assert.Single(await this.AuditAsync(organization).ConfigureAwait(true));
        Assert.Equal((caller.MemberId.Value, sender.Value, sent.Message), ((Guid)audit[0]!, (Guid)audit[1]!, (Guid)audit[2]!));
        using JsonDocument detail = JsonDocument.Parse((string)audit[3]!);
        Assert.Equal(
            ["messageId", "objectId", "roomId", "sizeBytes"],
            detail.RootElement.EnumerateObject().Select(static p => p.Name).Order(StringComparer.Ordinal));

        (MessageRecord pushed, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind pushKind) = Assert.Single(_pushes.Changed);
        Assert.Equal((sent.Message, RemovedFileKind.File, RoomTimelineEventKind.MessageEdited), (pushed.Id.Value, pushed.RemovedFile, pushKind));
        Assert.Equal(reader, Assert.Single(hiddenFrom.MemberIds));
        Assert.Equal([organization.Id], _forgotten);

        MessageMutationResult edit = await new PostgresMessageMutationStore(_db.Runtime)
            .EditMessageAsync(organization.Id, room, new MessageId(sent.Message), sender, "other words", _db.Now).ConfigureAwait(true);
        Assert.NotEqual(MessageMutationStatus.Updated, edit.Status);

        // Asked again: gone, and nothing more is written or pushed.
        FileDeletionOutcome again = await service.DeleteAsync(caller, [sent.Object], withCopies: true).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, Assert.Single(again.Items).Status);
        _ = Assert.Single(await this.AuditAsync(organization).ConfigureAwait(true));
        _ = Assert.Single(_pushes.Changed);
    }

    [Fact]
    public async Task OnlyAFileOfAChatMessageThatCanStillBeSeenIsDeleted()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Organization other = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Guid[] notAllowed =
        [
            await this.ObjectAsync(organization, room, StorageObjectPurpose.UserAvatar).ConfigureAwait(true),
            await this.ObjectAsync(organization, room, StorageObjectPurpose.RoomAvatar).ConfigureAwait(true),
            await this.ObjectAsync(organization, null, StorageObjectPurpose.OrganizationLogo).ConfigureAwait(true),
            await this.ObjectAsync(organization, null, StorageObjectPurpose.OmniMedia).ConfigureAwait(true),
            await this.ObjectAsync(organization, null, StorageObjectPurpose.StaffRecordFile).ConfigureAwait(true),
            await this.ObjectAsync(organization, null, StorageObjectPurpose.DataExport).ConfigureAwait(true),
            await this.ObjectAsync(organization, room, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true),
        ];
        // A message cannot turn another kind of file into one that may be deleted.
        Guid picture = await this.ObjectAsync(organization, room, StorageObjectPurpose.RoomAvatar).ConfigureAwait(true);
        _ = await this.MessageAsync(organization, room, organization.Members[1], picture).ConfigureAwait(true);
        Sent atCustomer = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        await this.CustomerHoldsAsync(organization, atCustomer.Object).ConfigureAwait(true);
        Sent recalled = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET recalled_at = now() WHERE id = '{recalled.Message}'").ConfigureAwait(true);
        Sent gone = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE storage_object SET status = {(int)StorageObjectStatus.Recalled} WHERE id = '{gone.Object}'").ConfigureAwait(true);
        Sent theirs = await this.SendFileAsync(other, await this.ChannelAsync(other).ConfigureAwait(true), other.Members[1]).ConfigureAwait(true);
        FileDeletionService service = this.Service();

        FileDeletionOutcome outcome = await service
            .DeleteAsync(Caller(organization), [.. notAllowed, picture, atCustomer.Object, recalled.Object, gone.Object, theirs.Object, Guid.CreateVersion7()], withCopies: true)
            .ConfigureAwait(true);

        Assert.Equal(
            [.. Enumerable.Repeat(OpStatus.Forbidden, notAllowed.Length + 2), .. Enumerable.Repeat(OpStatus.NotFound, 4)],
            outcome.Items.Select(static i => i.Status));
        Assert.Equal((0L, false), (outcome.FreedBytes, outcome.KeptElsewhere));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
        Assert.Empty(_pushes.Changed);
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(theirs.Object).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheSameBytesInAnotherOrganizationAreNotTouched_AndNotCounted()
    {
        Organization a = await this.SeedAsync().ConfigureAwait(true);
        Organization b = await this.SeedAsync().ConfigureAwait(true);
        Sent mine = await this.SendFileAsync(a, await this.ChannelAsync(a).ConfigureAwait(true), a.Members[1], key: "shared-key").ConfigureAwait(true);
        Sent theirs = await this.SendFileAsync(b, await this.ChannelAsync(b).ConfigureAwait(true), b.Members[1], key: "shared-key").ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(a), [mine.Object], withCopies: true).ConfigureAwait(true);

        Assert.Equal((0, Size, false), (outcome.CopiesDeleted, outcome.FreedBytes, outcome.KeptElsewhere));
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(theirs.Object).ConfigureAwait(true));
        Assert.False(await this.RemovedAsync(theirs.Message).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WithoutBothRightsNothingHappens(bool mayRead, bool mayDelete)
    {
        string[] nodes =
        [
            .. mayRead ? [Permissions.ComplianceFileRead] : Array.Empty<string>(),
            .. mayDelete ? [Permissions.ComplianceFileDelete] : Array.Empty<string>(),
        ];
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, await this.ChannelAsync(organization).ConfigureAwait(true), organization.Members[0]).ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization, nodes: nodes), [sent.Object], withCopies: true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Empty(outcome.Items);
        Assert.False(await this.RemovedAsync(sent.Message).ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
    }

    // The caller's role has the priority of an administrator (200).
    [Theory]
    [InlineData("member", OpStatus.Ok)]
    [InlineData("admin", OpStatus.Forbidden)]
    [InlineData("owner", OpStatus.Forbidden)]
    public async Task AnotherMembersFile_NeedsAStrictlyLowerRank(string senderRole, OpStatus expected)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[1], senderRole).ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, await this.ChannelAsync(organization).ConfigureAwait(true), organization.Members[1]).ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [sent.Object], withCopies: false).ConfigureAwait(true);

        Assert.Equal(expected, Assert.Single(outcome.Items).Status);
        Assert.Equal(expected == OpStatus.Ok, await this.RemovedAsync(sent.Message).ConfigureAwait(true));
    }

    [Fact]
    public async Task OnesOwnFile_AnErasedMembersFile_AndEveryFileForAStandingOwner_NeedNoRank()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[0], "owner").ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[1], "owner").ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[2], "admin").ConfigureAwait(true);
        Sent own = await this.SendFileAsync(organization, room, organization.Members[0]).ConfigureAwait(true);
        Sent erased = await this.SendFileAsync(organization, room, organization.Members[2]).ConfigureAwait(true);
        Sent owners = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE member SET erased_at = now() WHERE id = '{organization.Members[2].Value}'").ConfigureAwait(true);
        FileDeletionService service = this.Service();

        // The lowest rank there is: only one's own file and the erased member's.
        FileDeletionOutcome low = await service
            .DeleteAsync(Caller(organization, priority: 1), [own.Object, erased.Object, owners.Object], withCopies: false)
            .ConfigureAwait(true);
        Assert.Equal([OpStatus.Ok, OpStatus.Ok, OpStatus.Forbidden], low.Items.Select(static i => i.Status));

        RequestContext owner = Caller(organization, standingOwner: true);
        FileDeletionOutcome asOwner = await service.DeleteAsync(owner, [owners.Object], withCopies: false).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, Assert.Single(asOwner.Items).Status);
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("room")]
    public async Task NothingIsDeletedUnderAHold(string holder)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync(Hold(holder, organization, room)).ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [sent.Object], withCopies: false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, Assert.Single(outcome.Items).Status);
        Assert.False(await this.RemovedAsync(sent.Message).ConfigureAwait(true));
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(sent.Object).ConfigureAwait(true));
        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("room")]
    public async Task AHoldBeingSetWhileTheDeletionRunsWins(string holder)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        FileDeletionService service = this.Service(TimeProvider.System);

        Task<FileDeletionOutcome> deleting;
        NpgsqlConnection connection = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using NpgsqlCommand hold = new(Hold(holder, organization, room), connection, transaction);
                _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(true);

                deleting = service.DeleteAsync(Caller(organization), [sent.Object], withCopies: false);
                await this.WaitForALockAsync().ConfigureAwait(true);
                await transaction.CommitAsync().ConfigureAwait(true);
            }
        }

        FileDeletionOutcome outcome = await deleting.ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, Assert.Single(outcome.Items).Status);
        Assert.False(await this.RemovedAsync(sent.Message).ConfigureAwait(true));
    }

    [Fact]
    public async Task ASlowDatabaseIsStillAnsweredInTime_AsNotReached()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent first = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        Sent second = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        FileDeletionService service = this.Service(TimeProvider.System);

        NpgsqlConnection connection = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using NpgsqlCommand busy = new($"UPDATE room SET name = name WHERE id = '{room.Value}'", connection, transaction);
                _ = await busy.ExecuteNonQueryAsync().ConfigureAwait(true);

                // The handler is cut off after 8 seconds.
                FileDeletionOutcome outcome = await service
                    .DeleteAsync(Caller(organization), [first.Object, second.Object], withCopies: true)
                    .WaitAsync(TimeSpan.FromSeconds(8))
                    .ConfigureAwait(true);

                Assert.Equal(OpStatus.Ok, outcome.Status);
                Assert.Equal([OpStatus.Unavailable, OpStatus.Unavailable], outcome.Items.Select(static i => i.Status));
            }
        }

        Assert.Empty(await this.AuditAsync(organization).ConfigureAwait(true));
        FileDeletionOutcome retried = await service.DeleteAsync(Caller(organization), [first.Object, second.Object], withCopies: false).ConfigureAwait(true);
        Assert.Equal([OpStatus.Ok, OpStatus.Ok], retried.Items.Select(static i => i.Status));
    }

    [Fact]
    public async Task RepeatedAndSimultaneousRequestsDeleteOnce()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, await this.ChannelAsync(organization).ConfigureAwait(true), organization.Members[1]).ConfigureAwait(true);
        FileDeletionService service = this.Service(TimeProvider.System);

        FileDeletionOutcome[] outcomes = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => service.DeleteAsync(Caller(organization), [sent.Object, sent.Object], withCopies: false))).ConfigureAwait(true);

        OpStatus[] statuses = [.. outcomes.Select(static o => Assert.Single(o.Items).Status)];
        Assert.Equal(1, statuses.Count(static s => s == OpStatus.Ok));
        Assert.Equal(7, statuses.Count(static s => s == OpStatus.NotFound));
        _ = Assert.Single(await this.AuditAsync(organization).ConfigureAwait(true));
        _ = Assert.Single(_pushes.Changed);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE organization_id = $1 AND mod_seq > seq", organization.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoMessagesHoldingOneObjectBothLoseIt()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent first = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        Guid second = await this.MessageAsync(organization, room, organization.Members[1], first.Object).ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [first.Object], withCopies: false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
        Assert.True(await this.RemovedAsync(first.Message).ConfigureAwait(true));
        Assert.True(await this.RemovedAsync(second).ConfigureAwait(true));
        Assert.Equal(2, (await this.AuditAsync(organization).ConfigureAwait(true)).Count);
        Assert.Equal(2, _pushes.Changed.Select(static p => p.Message.ModSeq).Distinct().Count());
        // The numbers of the room have no hole.
        Assert.Equal(4L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForwardedCopiesGoOnlyWhenAsked(bool withCopies)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Sent source = await this.SendFileAsync(organization, await this.ChannelAsync(organization).ConfigureAwait(true), organization.Members[1], key: "k").ConfigureAwait(true);
        Sent copy = await this.SendFileAsync(organization, await this.ChannelAsync(organization).ConfigureAwait(true), organization.Members[2], key: "k").ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [source.Object], withCopies).ConfigureAwait(true);

        Assert.Equal(withCopies, await this.RemovedAsync(copy.Message).ConfigureAwait(true));
        Assert.Equal(
            (withCopies ? 1 : 0, withCopies ? Size : 0, !withCopies),
            (outcome.CopiesDeleted, outcome.FreedBytes, outcome.KeptElsewhere));
    }

    [Fact]
    public async Task ACopyUnderHold_OfAHigherRank_OrAtACustomer_Stays()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        await this.GiveRoleAsync(organization, organization.Members[2], "admin").ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        RoomId heldRoom = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent source = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(true);
        Sent underHold = await this.SendFileAsync(organization, heldRoom, organization.Members[1], key: "k").ConfigureAwait(true);
        Sent ranked = await this.SendFileAsync(organization, room, organization.Members[2], key: "k").ConfigureAwait(true);
        Guid atCustomer = await this.ObjectAsync(organization, null, StorageObjectPurpose.OmniMedia, key: "k").ConfigureAwait(true);
        await this.CustomerHoldsAsync(organization, atCustomer).ConfigureAwait(true);
        await _db.ExecAdminAsync(Hold("room", organization, heldRoom)).ConfigureAwait(true);

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [source.Object], withCopies: true).ConfigureAwait(true);

        Assert.Equal((0, 0L, true), (outcome.CopiesDeleted, outcome.FreedBytes, outcome.KeptElsewhere));
        Assert.False(await this.RemovedAsync(underHold.Message).ConfigureAwait(true));
        Assert.False(await this.RemovedAsync(ranked.Message).ConfigureAwait(true));
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(atCustomer).ConfigureAwait(true));
        _ = Assert.Single(await this.AuditAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task AtMostFiftyCopiesGoInOneRequest()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent source = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(true);
        for (int i = 0; i < FileDeletionService.MaxCopies + 1; i++)
        {
            _ = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(true);
        }

        FileDeletionService service = this.Service(TimeProvider.System);
        FileDeletionOutcome outcome = await service.DeleteAsync(Caller(organization), [source.Object], withCopies: true).ConfigureAwait(true);

        Assert.Equal((FileDeletionService.MaxCopies, 0L, true), (outcome.CopiesDeleted, outcome.FreedBytes, outcome.KeptElsewhere));
        Assert.Equal(
            1L,
            await _db.AdminScalarAsync<long>(
                "SELECT count(*) FROM message WHERE organization_id = $1 AND attachment_object_id IS NOT NULL AND attachment_removed_at IS NULL",
                organization.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task ACopyMadeWhileTheOthersGoIsFoundToo()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent source = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(true);
        _ = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(true);
        Sent? late = null;

        // The second push is that of the first copy: a forward of it completes right then.
        _pushes.OnPush = async count =>
        {
            if (count == 2)
            {
                late = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(false);
            }
        };

        FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [source.Object], withCopies: true).ConfigureAwait(true);

        Assert.Equal((2, Size, false), (outcome.CopiesDeleted, outcome.FreedBytes, outcome.KeptElsewhere));
        Assert.True(await this.RemovedAsync(late!.Message).ConfigureAwait(true));
    }

    [Fact]
    public async Task AForwardBeingSentWhileItsSourceIsDeletedIsRefused()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId from = await this.ChannelAsync(organization).ConfigureAwait(true);
        RoomId to = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent source = await this.SendFileAsync(organization, from, organization.Members[1]).ConfigureAwait(true);
        RoomMessagingService messaging = new(
            _db.RoomAccess,
            _db.Timeline,
            _pushes,
            _db.Time,
            NullLogger.Instance,
            new PostgresStorageObjectStore(_db.Runtime),
            _db.Precheck,
            new SilentPresenceNotifier());
        SendMessageCommand forward = new()
        {
            RoomId = to,
            ClientMessageId = Guid.CreateVersion7(),
            Body = "forwarded",
            AttachmentObjectId = new StorageObjectId(source.Object),
        };

        Task<SendMessageResult> sending;
        NpgsqlConnection connection = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                // What a deletion does to the object, not yet committed: the checks before the send still see the old row.
                using NpgsqlCommand retire = new(
                    $"UPDATE storage_object SET status = {(int)StorageObjectStatus.Recalled} WHERE id = '{source.Object}'", connection, transaction);
                _ = await retire.ExecuteNonQueryAsync().ConfigureAwait(true);

                sending = messaging.SendMessageAsync(_db.Context(organization.Id, organization.Members[1]), forward);
                await this.WaitForALockAsync().ConfigureAwait(true);
                await transaction.CommitAsync().ConfigureAwait(true);
            }
        }

        SendMessageResult result = await sending.ConfigureAwait(true);
        Assert.NotEqual(OpStatus.Ok, result.Status);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", to.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheStoreRowAndTheBytesGoWhenThePurgeRuns_UnlessAnotherRowHoldsTheSameBytes()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent alone = await this.SendFileAsync(organization, room, organization.Members[1], key: "alone").ConfigureAwait(true);
        Sent deleted = await this.SendFileAsync(organization, room, organization.Members[1], key: "both").ConfigureAwait(true);
        Sent kept = await this.SendFileAsync(organization, room, organization.Members[1], key: "both").ConfigureAwait(true);
        _ = await this.Service().DeleteAsync(Caller(organization), [alone.Object, deleted.Object], withCopies: false).ConfigureAwait(true);
        FakeStoredObjectClient blobs = new();
        const string Rows = "SELECT count(*) FROM storage_object WHERE id = ANY($1)";
        Guid[] both = [alone.Object, deleted.Object];

        // Inside the hour of grace a link given before may still be in use.
        await this.PurgeAsync(organization, blobs, _db.Now.AddMinutes(30)).ConfigureAwait(true);
        Assert.Equal(2L, await _db.AdminScalarAsync<long>(Rows, both).ConfigureAwait(true));
        Assert.Empty(blobs.DeletedKeys);

        await this.PurgeAsync(organization, blobs, _db.Now.AddHours(2)).ConfigureAwait(true);

        Assert.Equal(0L, await _db.AdminScalarAsync<long>(Rows, both).ConfigureAwait(true));
        Assert.Equal(["alone"], blobs.DeletedKeys);
        Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(kept.Object).ConfigureAwait(true));
        Assert.Equal(
            2L,
            await _db.AdminScalarAsync<long>(
                "SELECT count(*) FROM message WHERE organization_id = $1 AND attachment_object_id IS NULL AND attachment_removed_at IS NOT NULL",
                organization.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task NoFileChangesWhenItsAuditRowCannotBeWritten()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync("REVOKE INSERT ON audit_log FROM nx_app").ConfigureAwait(true);
        try
        {
            FileDeletionOutcome outcome = await this.Service().DeleteAsync(Caller(organization), [sent.Object], withCopies: true).ConfigureAwait(true);

            Assert.Equal(OpStatus.Unavailable, Assert.Single(outcome.Items).Status);

            Assert.False(await this.RemovedAsync(sent.Message).ConfigureAwait(true));
            Assert.Equal((int)StorageObjectStatus.Committed, await this.StatusAsync(sent.Object).ConfigureAwait(true));
            Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
            Assert.Empty(_pushes.Changed);
        }
        finally
        {
            await _db.ExecAdminAsync("GRANT INSERT ON audit_log TO nx_app").ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ADatabaseErrorEndsTheRequest_AndStillSaysWhatWasDeleted()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent first = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(true);
        Sent second = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        Sent third = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        Sent copy = await this.SendFileAsync(organization, room, organization.Members[1], key: "k").ConfigureAwait(true);
        FaultingStore store = new(new PostgresFileDeletionStore(_db.Runtime)) { FailingFile = second.Object };

        FileDeletionOutcome outcome = await this.Service(store: store)
            .DeleteAsync(Caller(organization), [first.Object, second.Object, third.Object], withCopies: true).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, 0, true), (outcome.Status, outcome.CopiesDeleted, outcome.KeptElsewhere));
        Assert.Equal([OpStatus.Ok, OpStatus.Unavailable, OpStatus.Unavailable], outcome.Items.Select(static i => i.Status));
        Assert.False(await this.RemovedAsync(third.Message).ConfigureAwait(true));
        Assert.False(await this.RemovedAsync(copy.Message).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADatabaseErrorAfterTheFilesStillAnswers(bool atTheCopies)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, room, organization.Members[1]).ConfigureAwait(true);
        FaultingStore store = new(new PostgresFileDeletionStore(_db.Runtime)) { FailsCopies = atTheCopies, FailsSum = !atTheCopies };

        FileDeletionOutcome outcome = await this.Service(store: store)
            .DeleteAsync(Caller(organization), [sent.Object], withCopies: true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, Assert.Single(outcome.Items).Status);
        Assert.Equal((atTheCopies ? Size : 0, atTheCopies), (outcome.FreedBytes, outcome.KeptElsewhere));
    }

    [Fact]
    public async Task AMemberDeletesAtMostTwoThousandFilesAnHour_OverAllConnections()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await this.ChannelAsync(organization).ConfigureAwait(true);
        int files = FileDeletionService.HourLimit + 2;
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            SELECT '{organization.Id.Value}', md5('{organization.Id.Value}' || n)::uuid, '{organization.Members[1].Value}', '{room.Value}', {(int)StorageObjectPurpose.ChatAttachment},
                   'many/' || n, 'x', 'application/pdf', 1, {(int)StorageObjectStatus.Committed}, now(), now()
            FROM generate_series(1, {files}) AS n;
            INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes)
            SELECT '{organization.Id.Value}', gen_random_uuid(), '{room.Value}', n, n, '{organization.Members[1].Value}', 0, 'words', md5('{organization.Id.Value}' || n)::uuid, 'x', 'application/pdf', 1
            FROM generate_series(1, {files}) AS n;
            UPDATE room SET last_seq = {files} WHERE id = '{room.Value}';
            """).ConfigureAwait(true);
        Guid[] ids = [.. (await _db.AdminRowsAsync("SELECT id FROM storage_object WHERE organization_id = $1", organization.Id.Value).ConfigureAwait(true)).Select(static r => (Guid)r[0]!)];
        FileDeletionService service = this.Service();
        // Two connections of one member.
        RequestContext first = Caller(organization);
        RequestContext second = Caller(organization);

        for (int i = 0; i < FileDeletionService.HourLimit; i += FileDeletionService.MaxFiles)
        {
            FileDeletionOutcome outcome = await service
                .DeleteAsync(i % 40 == 0 ? first : second, ids[i..(i + FileDeletionService.MaxFiles)], withCopies: false)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, outcome.Status);
        }

        Guid[] beyond = ids[FileDeletionService.HourLimit..];
        FileDeletionOutcome one = await service.DeleteAsync(first, beyond, withCopies: false).ConfigureAwait(true);
        FileDeletionOutcome two = await service.DeleteAsync(second, beyond, withCopies: false).ConfigureAwait(true);

        Assert.Equal((OpStatus.RateLimited, OpStatus.RateLimited), (one.Status, two.Status));
        Assert.All(one.Items.Concat(two.Items), static i => Assert.Equal(OpStatus.Unavailable, i.Status));
        Assert.Equal(
            (long)FileDeletionService.HourLimit + 1,
            await _db.AdminScalarAsync<long>(
                "SELECT count(*) FROM audit_log WHERE organization_id = $1 AND action = $2", organization.Id.Value, (short)AuditAction.FileDeleted).ConfigureAwait(true));
        Assert.Equal(
            1L,
            await _db.AdminScalarAsync<long>(
                "SELECT count(*) FROM audit_log WHERE organization_id = $1 AND detail_json::text LIKE '%fileLimit%'", organization.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheLibraryFiguresHeldFromBeforeAreForgotten()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Sent sent = await this.SendFileAsync(organization, await this.ChannelAsync(organization).ConfigureAwait(true), organization.Members[1]).ConfigureAwait(true);
        FileLibraryService library = new(new PostgresFileLibraryStore(_db.Runtime), new NoLinks(), _db.Time);
        RequestContext caller = Caller(organization);
        Assert.Equal(Size, (await library.GetFiguresAsync(caller).ConfigureAwait(true)).Figures!.Totals.Sum(static t => t.SizeBytes));

        _ = await this.Service(forget: library.Forget).DeleteAsync(caller, [sent.Object], withCopies: false).ConfigureAwait(true);

        Assert.Equal(0L, (await library.GetFiguresAsync(caller).ConfigureAwait(true)).Figures!.Totals.Sum(static t => t.SizeBytes));
    }

    private static string Hold(string holder, Organization organization, RoomId room)
        => holder == "organization"
            ? $"UPDATE organization SET legal_hold = true WHERE id = '{organization.Id.Value}'"
            : $"UPDATE room SET legal_hold = true WHERE id = '{room.Value}'";

    // A caller in no room, with a role of the given priority and both file rights unless told otherwise, or the owner's role.
    private static RequestContext Caller(Organization organization, string[]? nodes = null, short priority = SystemRoleCatalog.AdminPriority, bool standingOwner = false)
    {
        OrganizationRoleDefinition role = standingOwner
            ? SystemRoleCatalog.CreateSystemRoles(organization.Id, DateTimeOffset.UnixEpoch).Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)
            : new OrganizationRoleDefinition
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = organization.Id,
                Slug = "files",
                DisplayName = "files",
                Priority = priority,
                AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                Permissions = [.. nodes ?? [Permissions.ComplianceFileRead, Permissions.ComplianceFileDelete]],
                CreatedAt = DateTimeOffset.UnixEpoch,
            };
        return new RequestContext(
            organization.Id,
            organization.Members[0],
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            default,
            EffectivePermissionSet.FromDefinitions([role]),
            0,
            1,
            CancellationToken.None);
    }

    private FileDeletionService Service(
        TimeProvider? time = null,
        Action<OrganizationId>? forget = null,
        IFileDeletionStore? store = null,
        IChannelMessageStore? channelMessages = null)
    {
        PostgresMemberRoleBatchStore batch = new(_db.Runtime);
        return new FileDeletionService(
            store ?? new PostgresFileDeletionStore(_db.Runtime),
            new PostgresFileLibraryStore(_db.Runtime),
            _db.Identity.Members,
            new MemberPermissionResolver(_db.Identity.Roles, batch, _db.Identity.Members, new NoSessions(), _db.Time),
            _pushes,
            channelMessages ?? new PostgresChannelMessageStore(_db.Runtime),
            _channelPushes,
            forget ?? _forgotten.Add,
            time ?? _db.Time,
            NullLogger.Instance);
    }

    private Task PurgeAsync(Organization organization, FakeStoredObjectClient blobs, DateTimeOffset now)
        => new RetentionPurgeService(
                new PostgresRetentionStore(_db.Runtime),
                new PostgresStorageObjectDeletionQueue(_db.Runtime),
                blobs,
                new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
                new FakeTimeProvider(now),
                RetentionFailureLogger.Instance)
            .PurgeOrganizationAsync(organization.Id, CancellationToken.None);

    private async Task<Organization> SeedAsync()
    {
        (OrganizationId id, List<MemberId> members) = await _db.SeedOrganizationAsync("del", 3).ConfigureAwait(false);
        return new Organization(id, members);
    }

    private Task<RoomId> ChannelAsync(Organization organization)
        => _db.CreateChannelAsync(organization.Id, RoomKind.PrivateChannel, organization.Members[0], organization.Members);

    private async Task<Sent> SendFileAsync(Organization organization, RoomId room, MemberId sender, string? key = null)
    {
        Guid objectId = await this.ObjectAsync(organization, room, StorageObjectPurpose.ChatAttachment, key, sender).ConfigureAwait(false);
        return new Sent(objectId, await this.MessageAsync(organization, room, sender, objectId).ConfigureAwait(false));
    }

    private async Task<Guid> ObjectAsync(Organization organization, RoomId? room, StorageObjectPurpose purpose, string? key = null, MemberId? uploader = null)
    {
        Guid objectId = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            string.Create(CultureInfo.InvariantCulture, $"""
                INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
                VALUES ('{organization.Id.Value}', '{objectId}', '{(uploader ?? organization.Members[0]).Value}', {(room is { } r ? $"'{r.Value}'" : "NULL")}, {(int)purpose},
                        '{key ?? objectId.ToString("N")}', 'invented.pdf', 'application/pdf', {Size}, {(int)StorageObjectStatus.Committed}, now(), now())
                """)).ConfigureAwait(false);
        return objectId;
    }

    private async Task<Guid> MessageAsync(Organization organization, RoomId room, MemberId sender, Guid objectId)
    {
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization.Id, _db.Request(room, sender, "words beside the file")).ConfigureAwait(false);
        Guid id = sent.Message!.Id.Value;
        await _db.ExecAdminAsync(
            $"""
            UPDATE message SET attachment_object_id = '{objectId}', attachment_file_name = 'invented.pdf', attachment_content_type = 'application/pdf',
                   attachment_size_bytes = {Size}, attachment_count = 1
            WHERE id = '{id}'
            """).ConfigureAwait(false);
        return id;
    }

    private async Task CustomerHoldsAsync(Organization organization, Guid objectId)
        => await _db.ExecAdminAsync(
            $"""
            SET session_replication_role = replica;
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state)
              VALUES ('{organization.Id.Value}', gen_random_uuid(), 1, gen_random_uuid(), 1, '{objectId}', 'invented.pdf', 'application/pdf', {Size}, 1);
            SET session_replication_role = DEFAULT;
            """).ConfigureAwait(false);

    private async Task GiveRoleAsync(Organization organization, MemberId member, string slug)
        => await _db.ExecAdminAsync(
            $"""
            DELETE FROM member_role WHERE organization_id = '{organization.Id.Value}' AND member_id = '{member.Value}';
            INSERT INTO member_role (organization_id, member_id, role_id)
              SELECT organization_id, '{member.Value}', id FROM organization_role WHERE organization_id = '{organization.Id.Value}' AND slug = '{slug}';
            """).ConfigureAwait(false);

    private async Task<int> StatusAsync(Guid objectId)
        => await _db.AdminScalarAsync<int>("SELECT status FROM storage_object WHERE id = $1", objectId).ConfigureAwait(false);

    private async Task<bool> RemovedAsync(Guid messageId)
        => await _db.AdminScalarAsync<bool>("SELECT attachment_removed_at IS NOT NULL FROM message WHERE id = $1", messageId).ConfigureAwait(false);

    private Task<List<object?[]>> AuditAsync(Organization organization)
        => _db.AdminRowsAsync(
            "SELECT actor_member_id, target_member_id, target_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action = $2",
            organization.Id.Value,
            (short)AuditAction.FileDeleted);

    private async Task WaitForALockAsync()
    {
        for (int i = 0; i < 200; i++)
        {
            if (await _db.AdminScalarAsync<long>(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ConfigureAwait(false) > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        }
    }

    private sealed record Organization(OrganizationId Id, List<MemberId> Members);

    private sealed record Sent(Guid Object, Guid Message);

    private sealed class StoreFault : DbException
    {
    }

    // The real store, failing where a test says.
    private sealed class FaultingStore(IFileDeletionStore inner) : IFileDeletionStore
    {
        public Guid FailingFile { get; init; }

        public bool FailsCopies { get; init; }

        public bool FailsSum { get; init; }

        public Task<FileDeletionCandidate> InspectAsync(OrganizationId organizationId, Guid objectId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => objectId == this.FailingFile ? throw new StoreFault() : inner.InspectAsync(organizationId, objectId, nowUtc, ct);

        public Task<FileRemovalResult> RemoveAsync(OrganizationId organizationId, FileRemoval removal, Func<Guid, Guid, long, AuditLogEntry> audit, CancellationToken ct = default)
            => inner.RemoveAsync(organizationId, removal, audit, ct);

        public Task<IReadOnlyList<Guid>> ListCopiesAsync(OrganizationId organizationId, IReadOnlyList<string> objectKeys, IReadOnlyList<Guid> excluded, int limit, DateTimeOffset nowUtc, CancellationToken ct = default)
            => this.FailsCopies ? throw new StoreFault() : inner.ListCopiesAsync(organizationId, objectKeys, excluded, limit, nowUtc, ct);

        public Task<FileRemovalSum> SumFreedAsync(OrganizationId organizationId, IReadOnlyList<string> objectKeys, CancellationToken ct = default)
            => this.FailsSum ? throw new StoreFault() : inner.SumFreedAsync(organizationId, objectKeys, ct);

        public Task<CustomerFileRemovalResult> RemoveFromConversationsAsync(
            OrganizationId organizationId,
            CustomerFileRemoval removal,
            Func<CustomerFileHolder, long, AuditLogEntry> audit,
            CancellationToken ct = default)
            => inner.RemoveFromConversationsAsync(organizationId, removal, audit, ct);
    }

    private sealed class NoLinks : IStorageLinkIssuer
    {
        public Task<StorageLink?> IssueAsync(StoragePresignTicket ticket, CancellationToken ct) => Task.FromResult<StorageLink?>(null);
    }

    private sealed class NoSessions : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    // Records the pushes of changed messages.
    private sealed class RecordingPushes : IChatRealtimeNotifier
    {
        private readonly Lock _gate = new();
        private readonly List<(MessageRecord Message, MessageHiddenMembers HiddenFrom, RoomTimelineEventKind Kind)> _changed = [];

        public IReadOnlyList<(MessageRecord Message, MessageHiddenMembers HiddenFrom, RoomTimelineEventKind Kind)> Changed
        {
            get
            {
                lock (_gate)
                {
                    return [.. _changed];
                }
            }
        }

        public Func<int, Task>? OnPush { get; set; }

        public async Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            int count;
            lock (_gate)
            {
                _changed.Add((message, hiddenFrom, kind));
                count = _changed.Count;
            }

            if (this.OnPush is { } push)
            {
                await push(count).ConfigureAwait(false);
            }
        }

        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            IReadOnlyList<ConversationLabelRecord> labels,
            ulong? excludeConnectionKey = null,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
