// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>
/// Pins the observable behavior of <c>PostgresRoomTimelineStore.AppendMessageAsync</c> (seq allocation, fan-out rows, typed
/// rejections, idempotency, lock scope, isolation) so that the statement pipelining of prompt 106 cannot change it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChatSendPathCharacterizationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task AppendMessage_AfterPriorSeqConsumed_AssignsLastSeqPlusOneAndStampsFanOutRows()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("char-seq", 4).ConfigureAwait(true);
        MemberId sender = members[0];
        MemberId mentioned = members[1];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, sender, members).ConfigureAwait(true);

        for (int i = 1; i <= 3; i++)
        {
            ChatStoreAppendResult prior = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, sender)).ConfigureAwait(true);
            Assert.Equal(ChatStoreAppendStatus.Appended, prior.Status);
            Assert.Equal(i, prior.Message!.RoomSeq);
        }

        ChatStoreAppendResult fourth = await _db.Timeline.AppendMessageAsync(
            organization,
            _db.Request(room, sender, mentions: [mentioned])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, fourth.Status);
        Assert.Equal(4L, fourth.Message!.RoomSeq);
        Assert.Equal(4L, fourth.Message.ModSeq);
        Assert.Equal(4L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));

        List<object?[]> stored = await _db.AdminRowsAsync(
            "SELECT seq, mod_seq FROM message WHERE id = $1", fourth.Message.Id.Value).ConfigureAwait(true);
        object?[] row = Assert.Single(stored);
        Assert.Equal(4L, row[0]);
        Assert.Equal(4L, row[1]);

        List<object?[]> mentionRows = await _db.AdminRowsAsync(
            "SELECT member_id, seq FROM message_mention WHERE room_id = $1", room.Value).ConfigureAwait(true);
        object?[] mention = Assert.Single(mentionRows);
        Assert.Equal(mentioned.Value, mention[0]);
        Assert.Equal(4L, mention[1]);

        List<object?[]> outbox = await _db.AdminRowsAsync(
            "SELECT member_id, seq FROM notification_outbox WHERE room_id = $1 AND seq = 4", room.Value).ConfigureAwait(true);
        Assert.NotEmpty(outbox);
        Assert.All(outbox, static r => Assert.Equal(4L, r[1]));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1 AND seq > 4", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_ReplyWithMentionAndMutedRecipient_WritesExpectedRowsInOneTransaction()
    {
        (OrganizationId organization, List<MemberId> pool) = await _db.SeedOrganizationAsync("char-rep", 5).ConfigureAwait(true);
        MemberId sender = pool[0];
        MemberId replyTarget = pool[1];
        MemberId mentioned = pool[2];
        MemberId muted = pool[3];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, sender, pool).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"UPDATE room_member SET muted_until = TIMESTAMPTZ '2026-12-17 13:00:00+00' WHERE room_id = '{room.Value}' AND member_id = '{muted.Value}'").ConfigureAwait(true);

        ChatStoreAppendResult target = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, replyTarget, "target")).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, target.Status);

        long outboxBefore = await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true);
        ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(
            organization,
            _db.Request(room, sender, "reply", mentions: [mentioned], replyTo: target.Message!.Id)).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        long seq = result.Message!.RoomSeq;
        Assert.Equal(2L, seq);
        Assert.Equal(target.Message.Id, result.Message.ReplyToMessageId);

        IReadOnlyList<RoomMemberRecord> members = await _db.Rooms.ListRoomMembersAsync(organization, room).ConfigureAwait(true);
        List<(Guid Member, short Reason)> expected = [];
        foreach (RoomMemberRecord rec in members)
        {
            if (rec.MemberId == sender || (rec.MutedUntil is { } mu && mu > _db.Now))
            {
                continue;
            }

            NotificationReason? reason = NotificationPolicy.EvaluateReason(
                RoomKind.PrivateChannel,
                rec,
                rec.MemberId == mentioned,
                false,
                rec.MemberId == replyTarget);
            if (reason is not null)
            {
                expected.Add((rec.MemberId.Value, (short)reason.Value));
            }
        }

        List<object?[]> rows = await _db.AdminRowsAsync(
            "SELECT member_id, reason FROM notification_outbox WHERE room_id = $1 AND seq = $2", room.Value, seq).ConfigureAwait(true);
        List<(Guid, short)> actual = [.. rows.Select(static r => ((Guid)r[0]!, (short)r[1]!))];
        Assert.Equal(
            [.. expected.OrderBy(static e => e.Member).ThenBy(static e => e.Reason)],
            [.. actual.OrderBy(static e => e.Item1).ThenBy(static e => e.Item2)]);
        Assert.DoesNotContain(actual, e => e.Item1 == muted.Value);
        Assert.DoesNotContain(actual, e => e.Item1 == sender.Value);
        Assert.Contains(actual, e => e.Item1 == mentioned.Value);
        Assert.Contains(actual, e => e.Item1 == replyTarget.Value);
        Assert.True(await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true) == outboxBefore + rows.Count);

        Assert.Equal(1, await _db.AdminScalarAsync<int>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, mentioned.Value).ConfigureAwait(true));
        Assert.Equal(0, await _db.AdminScalarAsync<int>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, muted.Value).ConfigureAwait(true));
        Assert.Equal(0, await _db.AdminScalarAsync<int>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, sender.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1 AND seq = $2", room.Value, seq).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_RoomWithOnlySender_AppendsWithoutOutboxRows()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("char-solo", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], [members[0]]).ConfigureAwait(true);

        ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        Assert.Equal(1L, result.Message!.RoomSeq);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_DisappearingRoom_StoresExpiresAtFromLockedRoomSetting()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("char-exp", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET disappearing_seconds = 3600 WHERE id = '{room.Value}'").ConfigureAwait(true);

        ChatStoreAppendResult user = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);
        ChatStoreAppendResult system = await _db.Timeline.AppendMessageAsync(
            organization,
            _db.Request(room, members[0]) with { Kind = MessageKind.System }).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, user.Status);
        Assert.Equal(ChatStoreAppendStatus.Appended, system.Status);
        Assert.Equal(_db.Now.AddHours(1), user.Message!.ExpiresAt);
        Assert.Null(system.Message!.ExpiresAt);

        List<object?[]> userRow = await _db.AdminRowsAsync("SELECT expires_at FROM message WHERE id = $1", user.Message.Id.Value).ConfigureAwait(true);
        Assert.Equal(_db.Now.AddHours(1), new DateTimeOffset((DateTime)Assert.Single(userRow)[0]!, TimeSpan.Zero));
        List<object?[]> systemRow = await _db.AdminRowsAsync("SELECT expires_at FROM message WHERE id = $1", system.Message.Id.Value).ConfigureAwait(true);
        Assert.Null(Assert.Single(systemRow)[0]);
    }

    [Fact]
    public async Task AppendMessage_SequentialDuplicate_ReturnsStoredRecordAndWritesNothing()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("char-dup", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();

        ChatStoreAppendResult first = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "first", clientId)).ConfigureAwait(true);
        long lastSeq = await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true);
        long messages = await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true);
        long outbox = await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true);

        ChatStoreAppendResult second = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "different body", clientId)).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, first.Status);
        Assert.Equal(ChatStoreAppendStatus.Duplicate, second.Status);
        Assert.Equal(first.Message!.Id, second.Message!.Id);
        Assert.Equal(first.Message.RoomSeq, second.Message.RoomSeq);
        Assert.Equal(first.Message.CreatedAt, second.Message.CreatedAt);
        Assert.Equal("first", second.Message.Body);
        Assert.Equal(lastSeq, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(messages, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(outbox, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_EveryRejection_LeavesNoRowsAndBurnsNoSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("char-rej", 4).ConfigureAwait(true);
        MemberId outsider = members[3];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1], members[2]]).ConfigureAwait(true);
        RoomId archived = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        _ = await _db.Moderation.DeleteRoomAsync(organization, archived, default, _db.Now).ConfigureAwait(true);
        RoomId modOnly = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        _ = await _db.Moderation.UpdateRoomManagementAsync(organization, modOnly, RoomMemberPermissions.None, false, true, 0).ConfigureAwait(true);
        RoomId other = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        ChatStoreAppendResult foreign = await _db.Timeline.AppendMessageAsync(organization, _db.Request(other, members[0])).ConfigureAwait(true);

        async Task<(long Messages, long Mentions, long Outbox, long MentionCounts, long LastSeq)> SnapshotAsync()
        {
            return (
                await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE organization_id = $1", organization.Value).ConfigureAwait(false),
                await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE organization_id = $1", organization.Value).ConfigureAwait(false),
                await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE organization_id = $1", organization.Value).ConfigureAwait(false),
                await _db.AdminScalarAsync<long>("SELECT COALESCE(sum(mention_count), 0) FROM room_member WHERE organization_id = $1", organization.Value).ConfigureAwait(false),
                await _db.AdminScalarAsync<long>("SELECT COALESCE(sum(last_seq), 0) FROM room WHERE organization_id = $1", organization.Value).ConfigureAwait(false));
        }

        (long, long, long, long, long) before = await SnapshotAsync().ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.RoomNotFound, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(RoomId.NewVersion7(), members[1], mentions: [members[2]])).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.RoomArchived, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(archived, members[1], mentions: [members[0]])).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.NotMember, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, outsider, mentions: [members[1]])).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.PostForbidden, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(modOnly, members[1], mentions: [members[0]])).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.InvalidReplyTarget, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], mentions: [members[2]], replyTo: foreign.Message!.Id)).ConfigureAwait(true)).Status);

        Assert.Equal(before, await SnapshotAsync().ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));

        ChatStoreAppendResult ok = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1])).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, ok.Status);
        Assert.Equal(1L, ok.Message!.RoomSeq);
    }

    [Fact]
    public async Task AppendMessage_ConcurrentSendersAcrossTwoRooms_DoNotBlockEachOther()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("char-two", 3).ConfigureAwait(true);
        RoomId roomA = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        RoomId roomB = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand lockCmd = new($"SELECT 1 FROM room WHERE id = '{roomA.Value}' FOR UPDATE", holder, tx))
                {
                    _ = await lockCmd.ExecuteScalarAsync().ConfigureAwait(true);
                }

                Task<ChatStoreAppendResult> queued = _db.Timeline.AppendMessageAsync(organization, _db.Request(roomA, members[1]));

                using CancellationTokenSource cts = new(s_bound);
                while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%FOR UPDATE%' AND usename = 'nx_runtime'").ConfigureAwait(true) == 0)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    await Task.Yield();
                }

                ChatStoreAppendResult inB = await _db.Timeline.AppendMessageAsync(organization, _db.Request(roomB, members[1])).WaitAsync(s_bound).ConfigureAwait(true);
                Assert.Equal(ChatStoreAppendStatus.Appended, inB.Status);
                Assert.Equal(1L, inB.Message!.RoomSeq);
                Assert.False(queued.IsCompleted);

                await tx.CommitAsync().ConfigureAwait(true);
                ChatStoreAppendResult inA = await queued.WaitAsync(s_bound).ConfigureAwait(true);
                Assert.Equal(ChatStoreAppendStatus.Appended, inA.Status);
                Assert.Equal(1L, inA.Message!.RoomSeq);
            }
        }
    }

    [Fact]
    public async Task AppendMessage_OrganizationIsolation_BatchedReadsCannotSeeAnotherOrganizationsRoom()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("char-isoa", 3).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> b) = await _db.SeedOrganizationAsync("char-isob", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, a[0], a).ConfigureAwait(true);
        ChatStoreAppendResult first = await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(room, a[0])).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, first.Status);

        long messages = await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true);
        long outbox = await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true);

        ChatStoreAppendResult crossOrganization = await _db.Timeline.AppendMessageAsync(
            organizationB,
            _db.Request(room, b[0], mentions: [a[1]])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.RoomNotFound, crossOrganization.Status);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(messages, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(outbox, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }
}
