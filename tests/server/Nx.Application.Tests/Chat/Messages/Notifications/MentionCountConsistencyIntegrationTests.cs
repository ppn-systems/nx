// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Retention;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Retention;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Application.Retention;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Notifications;

/// <summary>
/// <c>room_member.mention_count</c> stays consistent with <c>MarkRoomRead</c>'s recompute after recall and after the retention purge
/// (real PostgreSQL, RLS-bound runtime role).
/// </summary>
[Trait("Category", "Integration")]
public sealed class MentionCountConsistencyIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresMessageMutationStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresMessageMutationStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Recall_UnreadMentionedMember_CountDropsByOne()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rc1", 2).ConfigureAwait(true);
        MessageId msg = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));

        await this.RecallAsync(organization, room, msg, members[0]).ConfigureAwait(true);

        Assert.Equal(0, await this.CountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_MentionedMemberAlreadyRead_CountUnchanged()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rc2", 2).ConfigureAwait(true);
        MessageId first = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        _ = await _db.Timeline.MarkRoomReadAsync(organization, room, members[1], 1L).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));

        await this.RecallAsync(organization, room, first, members[0]).ConfigureAwait(true);

        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_MentionedMemberWhoClearedHistoryPastIt_CountUnchanged()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rc3", 2).ConfigureAwait(true);
        MessageId first = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = 1 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}';").ConfigureAwait(true);
        _ = await _db.Timeline.MarkRoomReadAsync(organization, room, members[1], 0L).ConfigureAwait(true);
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));

        await this.RecallAsync(organization, room, first, members[0]).ConfigureAwait(true);

        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_OneOfTwoUnreadMentions_LeavesCountOne()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rc4", 2).ConfigureAwait(true);
        MessageId first = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        Assert.Equal(2, await this.CountAsync(room, members[1]).ConfigureAwait(true));

        await this.RecallAsync(organization, room, first, members[0]).ConfigureAwait(true);

        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_MessageAlreadyExcludedByEarlierMarkRoomRead_DoesNotDoubleDecrement()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rc5", 2).ConfigureAwait(true);
        MessageId first = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET expires_at = now() - interval '1 minute' WHERE room_id = '{room.Value}' AND seq = 1;").ConfigureAwait(true);
        _ = await _db.Timeline.MarkRoomReadAsync(organization, room, members[1], 0L).ConfigureAwait(true);
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));

        await this.RecallAsync(organization, room, first, members[0]).ConfigureAwait(true);

        // A blind decrement would give 0 (the expired message was already excluded by the recompute above).
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_RollbackPaths_LeaveMentionCountAndMentionRowsUnchanged()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rc6", 2).ConfigureAwait(true);
        MessageId msg = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);

        MessageMutationResult notAuthor = await _store
            .RecallMessageAsync(organization, room, msg, members[1], canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.NotAuthor, notAuthor.Status);
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));
        Assert.Equal(1L, await this.MentionRowsAsync(room).ConfigureAwait(true));

        await this.RecallAsync(organization, room, msg, members[0]).ConfigureAwait(true);
        MessageMutationResult noOp = await _store
            .RecallMessageAsync(organization, room, msg, members[0], canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.NoOp, noOp.Status);
        Assert.Equal(0, await this.CountAsync(room, members[1]).ConfigureAwait(true));
        Assert.Equal(0L, await this.MentionRowsAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_ExpiredMessageMentioningUnreadMember_MentionCountRecomputedToZero()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("pg1", 2).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await this.ExpireAsync(room, 1).ConfigureAwait(true);

        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, await this.CountAsync(room, members[1]).ConfigureAwait(true));
        Assert.Equal(0L, await this.MentionRowsAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_ExpiredMessage_OtherUnreadMentionRemains_CountIsOne()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("pg2", 2).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await this.ExpireAsync(room, 1).ConfigureAwait(true);

        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));
        Assert.Equal(1L, await this.MentionRowsAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_ClearedHistory_RecomputesCountsOfMentionedMembers()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("pg3", 2).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"""
            UPDATE room SET allow_new_member_history = false WHERE organization_id = '{organization.Value}' AND id = '{room.Value}';
            UPDATE room_member SET cleared_before_seq = 1 WHERE room_id = '{room.Value}';
            """).ConfigureAwait(true);
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));

        _ = await this.Service(clearedHistory: true).PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, await this.CountAsync(room, members[1]).ConfigureAwait(true));
        Assert.Equal(0L, await this.MentionRowsAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_SecondRun_LeavesMentionCountsUnchanged()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("pg4", 2).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await this.ExpireAsync(room, 1).ConfigureAwait(true);
        RetentionPurgeService service = this.Service();
        _ = await service.PurgeOrganizationAsync(organization, default).ConfigureAwait(true);
        int after = await this.CountAsync(room, members[1]).ConfigureAwait(true);

        RetentionPassResult second = await service.PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, second.MessagesTombstoned);
        Assert.Equal(after, await this.CountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_MemberRowLockedByConcurrentTransaction_IsSkippedAndHealedByNextMarkRoomRead()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("pg5", 2).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await this.ExpireAsync(room, 1).ConfigureAwait(true);

        NpgsqlConnection conn = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new($"SELECT 1 FROM room_member WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}' FOR UPDATE;", conn, tx))
                {
                    _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);
                }

                _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);
                await tx.RollbackAsync().ConfigureAwait(true);
            }
        }

        // The purge never waited: the mention row is gone but the locked member's counter kept its old value ...
        Assert.Equal(0L, await this.MentionRowsAsync(room).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(room, members[1]).ConfigureAwait(true));

        // ... and the next MarkRoomRead (a full recompute) heals it.
        (long LastReadSeq, int MentionCount)? healed = await _db.Timeline.MarkRoomReadAsync(organization, room, members[1], 0L).ConfigureAwait(true);
        Assert.Equal(0, healed!.Value.MentionCount);
        Assert.Equal(0, await this.CountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_TombstoneBatch_MessagesTombstonedCountsMessagesNotMentionRows()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("pg6", 4).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], [members[1], members[2], members[3]]).ConfigureAwait(true);
        await this.ExpireAsync(room, 1).ConfigureAwait(true);
        DateTimeOffset now = _db.Now;

        TombstoneBatchResult result = await new PostgresRetentionStore(_db.Runtime)
            .TombstoneExpiredMessagesAsync(organization, now.AddHours(-1), now, 100, default).ConfigureAwait(true);

        Assert.Equal(1, result.MessagesTombstoned);
        Assert.Equal(0L, await this.MentionRowsAsync(room).ConfigureAwait(true));
        foreach (MemberId member in members.Skip(1))
        {
            Assert.Equal(0, await this.CountAsync(room, member).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Purge_MentionRecompute_IsOrganizationScoped()
    {
        (OrganizationId organizationA, List<MemberId> membersA, RoomId roomA) = await this.SeedAsync("pg7a", 2).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> membersB, RoomId roomB) = await this.SeedAsync("pg7b", 2).ConfigureAwait(true);
        foreach ((OrganizationId organization, List<MemberId> members, RoomId room) in new[] { (organizationA, membersA, roomA), (organizationB, membersB, roomB) })
        {
            _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
            await this.ExpireAsync(room, 1).ConfigureAwait(true);
        }

        _ = await this.Service().PurgeOrganizationAsync(organizationA, default).ConfigureAwait(true);

        Assert.Equal(0, await this.CountAsync(roomA, membersA[1]).ConfigureAwait(true));
        Assert.Equal(0L, await this.MentionRowsAsync(roomA).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(roomB, membersB[1]).ConfigureAwait(true));
        Assert.Equal(1L, await this.MentionRowsAsync(roomB).ConfigureAwait(true));
    }

    [Fact]
    public async Task RecomputeMentionCounts_AgreesWithMarkRoomRead_ForTheSameRoomState()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("agree", 2).ConfigureAwait(true);
        for (int i = 0; i < 6; i++)
        {
            _ = await this.SendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        }

        await _db.ExecAdminAsync(
            $"""
            UPDATE message SET expires_at = now() - interval '1 minute' WHERE room_id = '{room.Value}' AND seq = 2;
            UPDATE message SET recalled_at = now() WHERE room_id = '{room.Value}' AND seq = 3;
            UPDATE room_member SET cleared_before_seq = 1, last_read_seq = 1 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}';
            """).ConfigureAwait(true);

        NpgsqlConnection conn = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand recompute = new(MessageMutationSql.RecomputeMentionCounts, conn);
            _ = recompute.Parameters.AddWithValue(organization.Value);
            _ = recompute.Parameters.AddWithValue(new[] { room.Value });
            _ = recompute.Parameters.AddWithValue(new[] { members[1].Value });
            _ = recompute.Parameters.AddWithValue(DateTimeOffset.UtcNow);
            _ = await recompute.ExecuteNonQueryAsync().ConfigureAwait(true);
        }

        int recomputed = await this.CountAsync(room, members[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET mention_count = 99 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}';").ConfigureAwait(true);
        (long LastReadSeq, int MentionCount)? read = await _db.Timeline.MarkRoomReadAsync(organization, room, members[1], 0L).ConfigureAwait(true);

        Assert.Equal(read!.Value.MentionCount, recomputed);
        Assert.Equal(3, recomputed);
    }

    [Fact]
    public async Task SyncRooms_AllMentionCountCapped_ExcludesRecalledMessage()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("all1", 2).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "everyone", mentionAll: true)).ConfigureAwait(true);
        Assert.Equal(1, await this.AllMentionsAsync(organization, members[1], room).ConfigureAwait(true));

        await this.RecallAsync(organization, room, sent.Message!.Id, members[0]).ConfigureAwait(true);

        Assert.Equal(0, await this.AllMentionsAsync(organization, members[1], room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SyncRooms_AllMentionCountCapped_ExcludesPurgedMessage()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("all2", 2).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "everyone", mentionAll: true)).ConfigureAwait(true);
        Assert.Equal(1, await this.AllMentionsAsync(organization, members[1], room).ConfigureAwait(true));
        await this.ExpireAsync(room, 1).ConfigureAwait(true);

        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, await this.AllMentionsAsync(organization, members[1], room).ConfigureAwait(true));
    }

    private RetentionPurgeService Service(bool clearedHistory = false)
        => new(
            new PostgresRetentionStore(_db.Runtime),
            new PostgresStorageObjectDeletionQueue(_db.Runtime),
            new FakeStoredObjectClient(),
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults with { PurgeClearedHistory = clearedHistory }),
            _db.Time,
            RetentionFailureLogger.Instance);

    private async Task<(OrganizationId Organization, List<MemberId> Members, RoomId Room)> SeedAsync(string slug, int memberCount)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, memberCount).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        return (organization, members, room);
    }

    private async Task<MessageId> SendAsync(OrganizationId organization, RoomId room, MemberId sender, IReadOnlyList<MemberId> mentions)
    {
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, sender, "hello", mentions: mentions)).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, sent.Status);
        return sent.Message!.Id;
    }

    private async Task RecallAsync(OrganizationId organization, RoomId room, MessageId message, MemberId author)
    {
        MessageMutationResult result = await _store
            .RecallMessageAsync(organization, room, message, author, canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.Updated, result.Status);
    }

    private Task ExpireAsync(RoomId room, long seq)
        => _db.ExecAdminAsync($"UPDATE message SET expires_at = '{_db.Now.AddHours(-2).UtcDateTime:yyyy-MM-dd HH:mm:ss}+00' WHERE room_id = '{room.Value}' AND seq = {seq};");

    private async Task<int> CountAsync(RoomId room, MemberId member)
        => await _db.AdminScalarAsync<int>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, member.Value).ConfigureAwait(true);

    private async Task<long> MentionRowsAsync(RoomId room)
        => await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1", room.Value).ConfigureAwait(true);

    private async Task<int> AllMentionsAsync(OrganizationId organization, MemberId member, RoomId room)
    {
        IReadOnlyList<RoomSummaryRecord> rooms = await _db.Timeline.SyncRoomsAsync(organization, member).ConfigureAwait(true);
        return rooms.Single(r => r.RoomId == room).AllMentionCountCapped;
    }
}
