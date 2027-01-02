// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Infrastructure.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Testcontainers evidence for edit/recall: one room seq per effective change, rollback otherwise, tombstone, sync convergence, audit privacy.</summary>
[Trait("Category", "Integration")]
public sealed class MessageMutationStoreIntegrationTests : IAsyncLifetime
{
    private const string SecretBody = "very-secret-body-0451";

    private SendPathHarness _db = null!;
    private PostgresMessageMutationStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);
        _store = new PostgresMessageMutationStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task EditMessage_Success_AllocatesExactlyOneSeqAndSetsModSeqAndEditedAt()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("edit", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], SecretBody)).ConfigureAwait(true);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));

        MessageMutationResult edited = await _store.EditMessageAsync(organization, room, sent.Message!.Id, members[0], "new text", _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.Updated, edited.Status);
        Assert.Equal(2L, edited.Message!.ModSeq);
        Assert.Equal(1L, edited.Message.RoomSeq);
        Assert.Equal("new text", edited.Message.Body);
        Assert.Equal(2L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(2L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", sent.Message.Id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT seq FROM message WHERE id = $1", sent.Message.Id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE id = $1 AND edited_at IS NOT NULL", sent.Message.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task EditMessage_NoOpAndDenied_LeaveLastSeqUnchanged()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("editn", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], SecretBody)).ConfigureAwait(true);
        Guid id = sent.Message!.Id.Value;

        Assert.Equal(MessageMutationStatus.NoOp, (await _store.EditMessageAsync(organization, room, sent.Message.Id, members[0], SecretBody, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(MessageMutationStatus.NotAuthor, (await _store.EditMessageAsync(organization, room, sent.Message.Id, members[1], "x", _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(MessageMutationStatus.NotFound, (await _store.EditMessageAsync(organization, room, MessageId.NewVersion7(), members[0], "x", _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(MessageMutationStatus.NotFound, (await _store.EditMessageAsync(organization, RoomId.NewVersion7(), sent.Message.Id, members[0], "x", _db.Now).ConfigureAwait(true)).Status);

        await _db.ExecAdminAsync($"UPDATE message SET attachment_object_id = '{Guid.CreateVersion7()}' WHERE id = '{id}'").ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.NotEditable, (await _store.EditMessageAsync(organization, room, sent.Message.Id, members[0], "x", _db.Now).ConfigureAwait(true)).Status);

        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id).ConfigureAwait(true));
    }

    [Fact]
    public async Task RecallMessage_Success_NullsBodyClearsAttachmentPinMentionsAndPendingOutbox()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("recall", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline
            .AppendMessageAsync(organization, _db.Request(room, members[0], SecretBody, mentions: [members[1]]))
            .ConfigureAwait(true);
        Guid id = sent.Message!.Id.Value;
        Guid objectId = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{organization.Value}', '{objectId}', '{members[0].Value}', '{room.Value}', 4, 'k/{objectId}', 'plan.pdf', 'application/pdf', 10, 2, now(), now());
            UPDATE message SET attachment_object_id = '{objectId}', attachment_file_name = 'plan.pdf', attachment_content_type = 'application/pdf',
                   attachment_size_bytes = 10, attachment_width = 3, attachment_height = 4, attachment_count = 1,
                   pinned_at = now(), pinned_by = '{members[0].Value}'
            WHERE id = '{id}';
            """).ConfigureAwait(true);
        Assert.True(await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE seq = 1 AND room_id = $1", room.Value).ConfigureAwait(true) >= 1);
        long mentionBefore = await _db.AdminScalarAsync<long>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, members[1].Value).ConfigureAwait(true);
        Assert.True(mentionBefore >= 1);

        MessageMutationResult recalled = await _store
            .RecallMessageAsync(organization, room, sent.Message.Id, members[0], canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.Updated, recalled.Status);
        Assert.Equal(2L, recalled.Message!.ModSeq);
        Assert.Null(recalled.Message.Body);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE id = $1 AND body IS NULL AND recalled_at IS NOT NULL AND recalled_by = $2 AND pinned_at IS NULL AND pinned_by IS NULL", id, members[0].Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE id = $1 AND attachment_object_id IS NULL AND attachment_file_name = '' AND attachment_content_type = '' AND attachment_size_bytes = 0 AND attachment_width = 0 AND attachment_height = 0 AND attachment_count = 0", id).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1 AND seq = 1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1 AND seq = 1 AND state = 1", room.Value).ConfigureAwait(true));
        long mentionAfter = await _db.AdminScalarAsync<long>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, members[1].Value).ConfigureAwait(true);
        Assert.Equal(mentionBefore - 1, mentionAfter);
        Assert.True(mentionAfter >= 0);

        // The recalled attachment object is retired so download authorization (Committed only) denies it; the purge is left to a later sweep.
        Assert.Equal((int)StorageObjectStatus.Recalled, await _db.AdminScalarAsync<int>("SELECT status FROM storage_object WHERE id = $1", objectId).ConfigureAwait(true));
    }

    [Fact]
    public async Task RecallMessage_AttachmentObject_IsNoLongerDownloadableByRoomMembers()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("dl", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "with file")).ConfigureAwait(true);
        Guid objectId = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{organization.Value}', '{objectId}', '{members[0].Value}', '{room.Value}', 4, 'k/{objectId}', 'plan.pdf', 'application/pdf', 10, 2, now(), now());
            UPDATE message SET attachment_object_id = '{objectId}', attachment_file_name = 'plan.pdf', attachment_count = 1 WHERE id = '{sent.Message!.Id.Value}';
            """).ConfigureAwait(true);
        StorageService storage = new(
            new PostgresStorageObjectStore(_db.Runtime),
            _db.Rooms,
            _db.RoomAccess,
            _db.Identity.Members,
            new HmacKeccakStorageTicketSigner("recall-download-secret-2026"),
            _db.Time,
            "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());

        RequestObjectDownloadTicketOutcome before = await storage.RequestDownloadAsync(_db.Context(organization, members[1]), new StorageObjectId(objectId)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, before.Status);

        _ = await _store.RecallMessageAsync(organization, room, sent.Message.Id, members[0], true, false, ChatDomainPolicy.AuthorRecallWindow, _db.Now).ConfigureAwait(true);

        foreach (MemberId member in members)
        {
            RequestObjectDownloadTicketOutcome after = await storage.RequestDownloadAsync(_db.Context(organization, member), new StorageObjectId(objectId)).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, after.Status);
        }
    }

    [Fact]
    public async Task RecallMessage_TombstoneStaysInSyncRoomDelta()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("recsync", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], SecretBody)).ConfigureAwait(true);

        _ = await _store.RecallMessageAsync(organization, room, sent.Message!.Id, members[0], true, false, ChatDomainPolicy.AuthorRecallWindow, _db.Now).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 1, 100).ConfigureAwait(true);
        Assert.Equal(2L, await this.LastSeqAsync(room).ConfigureAwait(true));
        MessageRecord row = Assert.Single(delta);
        Assert.Equal(sent.Message.Id, row.Id);
        _ = Assert.NotNull(row.RecalledAt);
        Assert.True(string.IsNullOrEmpty(row.Body));
        Assert.Equal(2L, row.ModSeq);
    }

    [Fact]
    public async Task EditThenRecall_OfflineClientConverges_SyncRoomReturnsOnlyLatestState()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("conv", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "v1")).ConfigureAwait(true);

        _ = await _store.EditMessageAsync(organization, room, sent.Message!.Id, members[0], "v2", _db.Now).ConfigureAwait(true);
        _ = await _store.RecallMessageAsync(organization, room, sent.Message.Id, members[0], true, false, ChatDomainPolicy.AuthorRecallWindow, _db.Now).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 1, 100).ConfigureAwait(true);
        Assert.Equal(3L, await this.LastSeqAsync(room).ConfigureAwait(true));
        MessageRecord row = Assert.Single(delta);
        Assert.Equal(3L, row.ModSeq);
        _ = Assert.NotNull(row.RecalledAt);
        Assert.True(string.IsNullOrEmpty(row.Body));
    }

    [Fact]
    public async Task RecallMessage_ByModerator_WritesAuditRowWithoutBodyText()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("audit", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], SecretBody)).ConfigureAwait(true);

        MessageMutationResult denied = await _store.RecallMessageAsync(organization, room, sent.Message!.Id, members[0], true, false, ChatDomainPolicy.AuthorRecallWindow, _db.Now).ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.NotAuthor, denied.Status);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));

        MessageMutationResult removed = await _store.RecallMessageAsync(organization, room, sent.Message.Id, members[0], true, true, ChatDomainPolicy.AuthorRecallWindow, _db.Now.AddDays(30)).ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.Updated, removed.Status);

        List<object?[]> rows = await _db.AdminRowsAsync(
            "SELECT action, target_kind, target_id, target_member_id, detail_json::text FROM audit_log WHERE action = 29 AND target_id = $1",
            sent.Message.Id.Value).ConfigureAwait(true);
        object?[] audit = Assert.Single(rows);
        Assert.Equal((short)5, Convert.ToInt16(audit[1], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(members[1].Value, (Guid)audit[3]!);
        string detail = (string)audit[4]!;
        Assert.DoesNotContain(SecretBody, detail, StringComparison.Ordinal);
        Assert.Contains("moderator_remove", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecallMessage_AuthorAfterWindowWithoutRemovalRight_IsWindowExpiredAndRollsBack()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("window", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], SecretBody)).ConfigureAwait(true);

        MessageMutationResult late = await _store
            .RecallMessageAsync(organization, room, sent.Message!.Id, members[0], true, false, ChatDomainPolicy.AuthorRecallWindow, _db.Now.AddHours(25))
            .ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.WindowExpired, late.Status);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE id = $1 AND recalled_at IS NULL AND body IS NOT NULL", sent.Message.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task ConcurrentEditAndSend_BothCommit_SeqsAreContiguousAndUnique()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("conc", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult first = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "seed")).ConfigureAwait(true);

        Task<MessageMutationResult> edit = _store.EditMessageAsync(organization, room, first.Message!.Id, members[0], "edited", _db.Now);
        Task<ChatStoreAppendResult>[] sends = [.. Enumerable.Range(0, 4).Select(i => _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], $"m{i}")))];
        _ = await Task.WhenAll(sends.Cast<Task>().Append(edit)).ContinueWith(static _ => 0, TaskScheduler.Default).ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.Updated, (await edit.ConfigureAwait(true)).Status);
        long head = await this.LastSeqAsync(room).ConfigureAwait(true);
        Assert.Equal(6L, head);
        List<object?[]> seqs = await _db.AdminRowsAsync("SELECT seq, mod_seq FROM message WHERE room_id = $1 ORDER BY seq", room.Value).ConfigureAwait(true);
        Assert.Equal(5, seqs.Count);
        Assert.Equal(5, seqs.Select(static r => (long)r[0]!).Distinct().Count());
        Assert.Equal(5, seqs.Select(static r => (long)r[1]!).Distinct().Count());
        Assert.All(seqs, static r => Assert.True((long)r[1]! >= (long)r[0]!));
    }

    [Fact]
    public async Task ReplyToRecalledMessage_StillSyncs_ReplyToMessageIdIntact()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("reply", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult target = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], SecretBody)).ConfigureAwait(true);
        ChatStoreAppendResult reply = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], "re", replyTo: target.Message!.Id)).ConfigureAwait(true);

        _ = await _store.RecallMessageAsync(organization, room, target.Message.Id, members[0], true, false, ChatDomainPolicy.AuthorRecallWindow, _db.Now).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 0, 100).ConfigureAwait(true);
        Assert.Equal(2, delta.Count);
        MessageRecord replyRow = delta.Single(m => m.Id == reply.Message!.Id);
        Assert.Equal(target.Message.Id, replyRow.ReplyToMessageId);
        _ = Assert.NotNull(delta.Single(m => m.Id == target.Message.Id).RecalledAt);
    }

    private Task<long> LastSeqAsync(RoomId room) => _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value);
}
