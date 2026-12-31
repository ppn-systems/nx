// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>
/// Testcontainers evidence that every chat read returning a message body or a count hides expired messages and messages at or
/// below the member's <c>cleared_before_seq</c> in SQL, with exact <c>Limited</c>/<c>HasMore</c> flags.
/// Expiry is always set relative to the database clock (<c>now()</c>), never from the harness fake clock.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChatReadVisibilityStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresMessagePinStore _pins = null!;
    private PostgresMessageSearchStore _search = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _pins = new PostgresMessagePinStore(_db.Runtime);
        _search = new PostgresMessageSearchStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SyncRooms_PinnedMessageExpired_ReturnsNoPinnedIdAndEmptyPreview()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvp1", 3, 3).ConfigureAwait(true);
        MessageId id = await this.IdOfAsync(room, 2).ConfigureAwait(true);
        _ = await _pins.SetMessagePinnedAsync(organization, room, id, members[0], true, _db.Now).ConfigureAwait(true);

        RoomSummaryRecord before = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Equal(id, before.PinnedMessageId);
        Assert.Equal("m2", before.PinnedMessagePreview);

        await this.ExpireAsync(room, 2).ConfigureAwait(true);

        RoomSummaryRecord summary = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Null(summary.PinnedMessageId);
        Assert.Equal(string.Empty, summary.PinnedMessagePreview);
    }

    [Fact]
    public async Task SyncRooms_NewestPinExpired_FallsBackToOlderUnexpiredPin()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvp2", 3, 3).ConfigureAwait(true);
        MessageId first = await this.IdOfAsync(room, 1).ConfigureAwait(true);
        MessageId second = await this.IdOfAsync(room, 2).ConfigureAwait(true);
        _ = await _pins.SetMessagePinnedAsync(organization, room, first, members[0], true, _db.Now).ConfigureAwait(true);
        _ = await _pins.SetMessagePinnedAsync(organization, room, second, members[0], true, _db.Now.AddMinutes(1)).ConfigureAwait(true);
        await this.ExpireAsync(room, 2).ConfigureAwait(true);

        RoomSummaryRecord summary = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);

        Assert.Equal(first, summary.PinnedMessageId);
        Assert.Equal("m1", summary.PinnedMessagePreview);
    }

    [Fact]
    public async Task SyncRooms_PinnedBeforeClearedSeq_IsHiddenOnlyForThatMember()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvp3", 3, 3).ConfigureAwait(true);
        MessageId id = await this.IdOfAsync(room, 2).ConfigureAwait(true);
        _ = await _pins.SetMessagePinnedAsync(organization, room, id, members[0], true, _db.Now).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 2).ConfigureAwait(true);

        RoomSummaryRecord cleared = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Null(cleared.PinnedMessageId);
        Assert.Equal(string.Empty, cleared.PinnedMessagePreview);

        foreach (MemberId other in new[] { members[0], members[2] })
        {
            RoomSummaryRecord summary = await this.SummaryAsync(organization, other, room).ConfigureAwait(true);
            Assert.Equal(id, summary.PinnedMessageId);
            Assert.Equal("m2", summary.PinnedMessagePreview);
        }
    }

    [Fact]
    public async Task SyncRooms_UnreadAndAllMentionCounts_ExcludeExpiredAndClearedMessages()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvc1", 3, 0).ConfigureAwait(true);
        for (int i = 1; i <= 5; i++)
        {
            bool all = i is 2 or 5;
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], body: $"m{i}", mentionAll: all)).ConfigureAwait(true);
        }

        await this.ExpireAsync(room, 2).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 3).ConfigureAwait(true);

        RoomSummaryRecord uncleared = await this.SummaryAsync(organization, members[2], room).ConfigureAwait(true);
        Assert.Equal(4, uncleared.UnreadCountCapped);
        Assert.Equal(1, uncleared.AllMentionCountCapped);

        RoomSummaryRecord cleared = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Equal(2, cleared.UnreadCountCapped);
        Assert.Equal(1, cleared.AllMentionCountCapped);

        RoomSummaryRecord sender = await this.SummaryAsync(organization, members[0], room).ConfigureAwait(true);
        Assert.Equal(0, sender.UnreadCountCapped);
        Assert.Equal(0, sender.AllMentionCountCapped);
    }

    [Fact]
    public async Task MarkRoomRead_RecomputesMentionCount_ExcludingExpiredAndClearedMentions()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvm1", 3, 0).ConfigureAwait(true);
        for (int i = 1; i <= 4; i++)
        {
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], body: $"m{i}", mentions: [members[1]])).ConfigureAwait(true);
        }

        await this.ExpireAsync(room, 2).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 3).ConfigureAwait(true);

        (long LastReadSeq, int MentionCount)? result = await _db.Timeline.MarkRoomReadAsync(organization, room, members[1], 0L).ConfigureAwait(true);

        _ = Assert.NotNull(result);
        Assert.Equal(1, result.Value.MentionCount);
    }

    [Fact]
    public async Task SyncRoomDelta_SkipsHiddenRows_AndLimitedCountsVisibleOnly()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvd1", 2, 60).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 58).ConfigureAwait(true);

        (bool clearedLimited, long[] clearedSeqs) = await this.DeltaAsync(organization, room, members[1], 0L, 10).ConfigureAwait(true);
        Assert.False(clearedLimited);
        Assert.Equal([59L, 60L], clearedSeqs);

        (bool fullLimited, long[] fullSeqs) = await this.DeltaAsync(organization, room, members[0], 0L, 10).ConfigureAwait(true);
        Assert.True(fullLimited);
        Assert.Equal([51L, 52L, 53L, 54L, 55L, 56L, 57L, 58L, 59L, 60L], fullSeqs);
    }

    [Fact]
    public async Task SyncRoomDelta_EditedHiddenMessage_IsNotReturnedToClearedMember()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvd2", 2, 60).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 58).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET mod_seq = 100 WHERE room_id = '{room.Value}' AND seq = 3").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET last_seq = 100 WHERE id = '{room.Value}'").ConfigureAwait(true);

        (bool clearedLimited, long[] clearedSeqs) = await this.DeltaAsync(organization, room, members[1], 60L, 10).ConfigureAwait(true);
        Assert.Empty(clearedSeqs);
        Assert.False(clearedLimited);

        (_, long[] fullSeqs) = await this.DeltaAsync(organization, room, members[0], 60L, 10).ConfigureAwait(true);
        Assert.Equal([3L], fullSeqs);
    }

    [Fact]
    public async Task SyncRoomDelta_NonMember_ReturnsNoRowsAndNotLimited()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvd3", 2, 60).ConfigureAwait(true);

        (bool strangerLimited, long[] strangerSeqs) = await this.DeltaAsync(organization, room, MemberId.NewVersion7(), 0L, 10).ConfigureAwait(true);
        Assert.Empty(strangerSeqs);
        Assert.False(strangerLimited);

        (OrganizationId organizationB, List<MemberId> membersB) = await _db.SeedOrganizationAsync("rvd3b", 2).ConfigureAwait(true);

        (_, long[] crossSeqs) = await this.DeltaAsync(organizationB, room, membersB[0], 0L, 10).ConfigureAwait(true);
        Assert.Empty(crossSeqs);

        (_, long[] foreignSeqs) = await this.DeltaAsync(organizationB, room, members[0], 0L, 10).ConfigureAwait(true);
        Assert.Empty(foreignSeqs);

        (bool hasMore, long[] historySeqs) = await this.HistoryAsync(organizationB, room, members[0], long.MaxValue, 10).ConfigureAwait(true);
        Assert.Empty(historySeqs);
        Assert.False(hasMore);

        (bool strangerHasMore, long[] strangerHistory) = await this.HistoryAsync(organization, room, MemberId.NewVersion7(), long.MaxValue, 10).ConfigureAwait(true);
        Assert.Empty(strangerHistory);
        Assert.False(strangerHasMore);
    }

    [Fact]
    public async Task GetRoomHistoryBefore_SkipsClearedAndExpired_AndHasMoreIsExact()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvh1", 3, 60).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 55).ConfigureAwait(true);

        (bool threeMore, long[] threeSeqs) = await this.HistoryAsync(organization, room, members[1], long.MaxValue, 3).ConfigureAwait(true);
        Assert.Equal([58L, 59L, 60L], threeSeqs);
        Assert.True(threeMore);

        (bool fiveMore, long[] fiveSeqs) = await this.HistoryAsync(organization, room, members[1], long.MaxValue, 5).ConfigureAwait(true);
        Assert.Equal([56L, 57L, 58L, 59L, 60L], fiveSeqs);
        Assert.False(fiveMore);

        await this.ExpireAsync(room, 59).ConfigureAwait(true);

        (bool expiredMore, long[] expiredSeqs) = await this.HistoryAsync(organization, room, members[1], long.MaxValue, 4).ConfigureAwait(true);
        Assert.Equal([56L, 57L, 58L, 60L], expiredSeqs);
        Assert.False(expiredMore);

        await this.ClearAsync(room, members[2], 60).ConfigureAwait(true);

        (bool noneMore, long[] noneSeqs) = await this.HistoryAsync(organization, room, members[2], long.MaxValue, 10).ConfigureAwait(true);
        Assert.Empty(noneSeqs);
        Assert.False(noneMore);
    }

    [Fact]
    public async Task GetNewestRoomMessages_Limited_AppliesClearedAndExpiry()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvn1", 2, 60).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 20).ConfigureAwait(true);

        (bool limited, long[] seqs) = await this.DeltaAsync(organization, room, members[1], 0L, 5).ConfigureAwait(true);

        Assert.True(limited);
        Assert.Equal([56L, 57L, 58L, 59L, 60L], seqs);
        Assert.DoesNotContain(seqs, static s => s <= 20);
    }

    [Fact]
    public async Task SetMessagePinned_ExpiredMessage_ReturnsNullAndLeavesLastSeqAndModSeq()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvx1", 2, 3).ConfigureAwait(true);
        MessageId id = await this.IdOfAsync(room, 2).ConfigureAwait(true);
        await this.ExpireAsync(room, 2).ConfigureAwait(true);
        long modSeqBefore = await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true);

        MessageRecord? result = (await _pins.SetMessagePinnedAsync(organization, room, id, members[0], true, _db.Now).ConfigureAwait(true))?.Message;

        Assert.Null(result);
        Assert.Equal(3L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(modSeqBefore, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SyncRooms_LastMessage_FollowsEachMembersClearedHistoryHiddenAndExpiredMessages()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvl1", 4, 4).ConfigureAwait(true);
        await this.ClearAsync(room, members[1], 4).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"INSERT INTO message_hidden (organization_id, room_id, message_id, member_id, hidden_at) SELECT organization_id, room_id, id, '{members[2].Value}', now() FROM message WHERE room_id = '{room.Value}' AND seq = 4").ConfigureAwait(true);

        RoomSummaryRecord plain = await this.SummaryAsync(organization, members[3], room).ConfigureAwait(true);
        Assert.Equal((4L, "m4", members[0]), (plain.LastMessageSeq, plain.LastMessagePreview, plain.LastMessageSenderId!.Value));
        Assert.Equal(await this.CreatedAtAsync(room, 4).ConfigureAwait(true), plain.LastActivityAt.UtcDateTime);
        Assert.False(plain.IsLastMessageSenderErased);
        Assert.Null(plain.LastMessageExpiresAt);

        await _db.ExecAdminAsync($"UPDATE member SET erased_at = now() WHERE id = '{members[0].Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET expires_at = '2100-01-02T03:04:05Z' WHERE room_id = '{room.Value}' AND seq = 4").ConfigureAwait(true);
        RoomSummaryRecord erased = await this.SummaryAsync(organization, members[3], room).ConfigureAwait(true);
        Assert.Equal((true, new DateTimeOffset(2100, 1, 2, 3, 4, 5, TimeSpan.Zero)), (erased.IsLastMessageSenderErased, erased.LastMessageExpiresAt!.Value));

        // Cleared history: no preview, and the room keeps a real time of its own.
        RoomSummaryRecord cleared = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Equal((0L, string.Empty), (cleared.LastMessageSeq, cleared.LastMessagePreview));
        Assert.Null(cleared.LastMessageSenderId);
        Assert.Equal(await this.JoinedAtAsync(room, members[1]).ConfigureAwait(true), cleared.LastActivityAt.UtcDateTime);

        RoomSummaryRecord hidden = await this.SummaryAsync(organization, members[2], room).ConfigureAwait(true);
        Assert.Equal((3L, "m3"), (hidden.LastMessageSeq, hidden.LastMessagePreview));

        await this.ExpireAsync(room, 4).ConfigureAwait(true);
        await this.ExpireAsync(room, 3).ConfigureAwait(true);

        RoomSummaryRecord expired = await this.SummaryAsync(organization, members[3], room).ConfigureAwait(true);
        Assert.Equal((2L, "m2"), (expired.LastMessageSeq, expired.LastMessagePreview));
    }

    [Fact]
    public async Task SyncRooms_LastMessage_RecalledHasNoText_AndAttachmentOnlyHasItsKind()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvl2", 2, 2).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"UPDATE message SET body = NULL, attachment_object_id = gen_random_uuid(), attachment_file_name = 'clip.mp4', attachment_content_type = 'application/octet-stream' WHERE room_id = '{room.Value}' AND seq = 2").ConfigureAwait(true);

        RoomSummaryRecord attachment = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Equal((string.Empty, LastMessageAttachmentKind.Video, false), (attachment.LastMessagePreview, attachment.LastMessageAttachment, attachment.IsLastMessageRecalled));

        // The body is left in place so that only the query keeps it from the reply.
        await _db.ExecAdminAsync($"UPDATE message SET body = 'secret', recalled_at = now() WHERE room_id = '{room.Value}' AND seq = 2").ConfigureAwait(true);

        RoomSummaryRecord recalled = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Equal((2L, string.Empty, LastMessageAttachmentKind.None, true), (recalled.LastMessageSeq, recalled.LastMessagePreview, recalled.LastMessageAttachment, recalled.IsLastMessageRecalled));
    }

    [Fact]
    public async Task SyncRooms_LastMessage_NewMemberWithoutHistory_SeesNoneOfIt()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvl3", 2, 3).ConfigureAwait(true);

        // What adding a member to a room without history does: the history is cleared up to the head.
        await this.ClearAsync(room, members[1], 3).ConfigureAwait(true);

        RoomSummaryRecord before = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Equal((0L, string.Empty), (before.LastMessageSeq, before.LastMessagePreview));

        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], body: "after")).ConfigureAwait(true);

        RoomSummaryRecord after = await this.SummaryAsync(organization, members[1], room).ConfigureAwait(true);
        Assert.Equal((4L, "after"), (after.LastMessageSeq, after.LastMessagePreview));
    }

    [Fact]
    public async Task SyncRooms_EmptyRoom_HasNoPreviewAndSortsByTheTimeTheMemberJoined()
    {
        (OrganizationId organization, List<MemberId> members, RoomId empty) = await this.SeedRoomAsync("rvl4", 2, 0).ConfigureAwait(true);
        RoomId busy = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(busy, members[0], body: "old")).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"UPDATE message SET created_at = (SELECT max(joined_at) FROM room_member WHERE room_id = '{empty.Value}') - interval '2 days' WHERE room_id = '{busy.Value}'").ConfigureAwait(true);

        IReadOnlyList<RoomSummaryRecord> rooms = await _db.Timeline.SyncRoomsAsync(organization, members[1]).ConfigureAwait(true);

        Assert.Equal([empty, busy], [.. rooms.Select(static r => r.RoomId)]);
        Assert.Equal((0L, string.Empty), (rooms[0].LastMessageSeq, rooms[0].LastMessagePreview));
        Assert.Equal(await this.JoinedAtAsync(empty, members[1]).ConfigureAwait(true), rooms[0].LastActivityAt.UtcDateTime);
    }

    [Fact]
    public async Task SyncRooms_LastMessage_OfAnotherOrganizationIsNeverShown()
    {
        (OrganizationId organizationA, List<MemberId> membersA, RoomId roomA) = await this.SeedRoomAsync("rvl5a", 2, 1).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> membersB, RoomId roomB) = await this.SeedRoomAsync("rvl5b", 2, 2).ConfigureAwait(true);

        RoomSummaryRecord a = Assert.Single(await _db.Timeline.SyncRoomsAsync(organizationA, membersA[1]).ConfigureAwait(true));
        RoomSummaryRecord b = Assert.Single(await _db.Timeline.SyncRoomsAsync(organizationB, membersB[1]).ConfigureAwait(true));

        Assert.Equal((roomA, "m1", membersA[0]), (a.RoomId, a.LastMessagePreview, a.LastMessageSenderId!.Value));
        Assert.Equal((roomB, "m2", membersB[0]), (b.RoomId, b.LastMessagePreview, b.LastMessageSenderId!.Value));
        Assert.Empty(await _db.Timeline.SyncRoomsAsync(organizationB, membersA[1]).ConfigureAwait(true));
    }

    // ---- characterization: must pass before and after the change ----

    [Fact]
    public async Task SearchRoomMessages_ExcludesClearedAndExpiredMessages()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvs1", 2, 0).ConfigureAwait(true);
        for (int i = 1; i <= 6; i++)
        {
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], body: $"quarterly report {i}")).ConfigureAwait(true);
        }

        await this.ClearAsync(room, members[1], 3).ConfigureAwait(true);
        await this.ExpireAsync(room, 5).ConfigureAwait(true);

        IReadOnlyList<MessageRecord> cleared = await _search.SearchRoomMessagesAsync(organization, room, members[1], "report", null, null, null, 50).ConfigureAwait(true);
        IReadOnlyList<MessageRecord> full = await _search.SearchRoomMessagesAsync(organization, room, members[0], "report", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal([4L, 6L], [.. cleared.Select(static m => m.RoomSeq).Order()]);
        Assert.Equal([1L, 2L, 3L, 4L, 6L], [.. full.Select(static m => m.RoomSeq).Order()]);
    }

    [Fact]
    public async Task SyncRoomDelta_RecalledMessage_ReturnsTombstoneWithNullBodyAndNoMentions()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvr1", 2, 60).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET recalled_at = now(), mod_seq = 61 WHERE room_id = '{room.Value}' AND seq = 2").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET last_seq = 61 WHERE id = '{room.Value}'").ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> messages) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 60L, 10).ConfigureAwait(true);

        MessageRecord row = Assert.Single(messages);
        Assert.Equal(2L, row.RoomSeq);
        Assert.Null(row.Body);
        _ = Assert.NotNull(row.RecalledAt);
        Assert.Empty(row.MentionIds);
    }

    [Fact]
    public async Task SyncRoomDelta_ModSeqCursor_AdvancesMonotonicallyAcrossPages()
    {
        // A page larger than the limit is answered with the newest page and Limited = true (client replaces its cache), so the
        // cursor contract is exercised with three non-limited syncs while messages arrive: 20, 20 and 10 new rows with limit 20.
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("rvq1", 2, 0).ConfigureAwait(true);
        List<long> seen = [];
        long cursor = 0L;
        int next = 1;
        foreach (int batch in new[] { 20, 20, 10 })
        {
            for (int i = 0; i < batch; i++)
            {
                _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], body: $"m{next++}")).ConfigureAwait(true);
            }

            (bool limited, IReadOnlyList<MessageRecord> messages) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], cursor, 20).ConfigureAwait(true);
            Assert.False(limited);
            seen.AddRange(messages.Select(static m => m.RoomSeq));
            long max = messages.Max(static m => m.ModSeq);
            Assert.True(max > cursor);
            cursor = max;
        }

        Assert.Equal(Enumerable.Range(1, 50).Select(static i => (long)i), seen);
    }

    private async Task<(OrganizationId Organization, List<MemberId> Members, RoomId Room)> SeedRoomAsync(string slug, int members, int messages)
    {
        (OrganizationId organization, List<MemberId> ids) = await _db.SeedOrganizationAsync(slug, members).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, ids[0], ids).ConfigureAwait(true);
        for (int i = 1; i <= messages; i++)
        {
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, ids[0], body: $"m{i}")).ConfigureAwait(true);
        }

        return (organization, ids, room);
    }

    private async Task<MessageId> IdOfAsync(RoomId room, long seq)
    {
        Guid id = await _db.AdminScalarAsync<Guid>("SELECT id FROM message WHERE room_id = $1 AND seq = $2", room.Value, seq).ConfigureAwait(true);
        return new MessageId(id);
    }

    private async Task<DateTime> CreatedAtAsync(RoomId room, long seq) =>
        await _db.AdminScalarAsync<DateTime>("SELECT created_at FROM message WHERE room_id = $1 AND seq = $2", room.Value, seq).ConfigureAwait(true);

    private async Task<DateTime> JoinedAtAsync(RoomId room, MemberId member) =>
        await _db.AdminScalarAsync<DateTime>("SELECT joined_at FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, member.Value).ConfigureAwait(true);

    private async Task<RoomSummaryRecord> SummaryAsync(OrganizationId organization, MemberId member, RoomId room)
    {
        IReadOnlyList<RoomSummaryRecord> rooms = await _db.Timeline.SyncRoomsAsync(organization, member).ConfigureAwait(true);
        return rooms.Single(r => r.RoomId == room);
    }

    private async Task<(bool Limited, long[] Seqs)> DeltaAsync(OrganizationId organization, RoomId room, MemberId member, long since, int limit)
    {
        (bool limited, IReadOnlyList<MessageRecord> messages) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, member, since, limit).ConfigureAwait(true);
        return (limited, [.. messages.Select(static m => m.RoomSeq)]);
    }

    private async Task<(bool HasMore, long[] Seqs)> HistoryAsync(OrganizationId organization, RoomId room, MemberId member, long before, int limit)
    {
        (bool hasMore, IReadOnlyList<MessageRecord> messages) = await _db.Timeline.GetRoomHistoryBeforeAsync(organization, room, member, before, limit).ConfigureAwait(true);
        return (hasMore, [.. messages.Select(static m => m.RoomSeq)]);
    }

    private Task ExpireAsync(RoomId room, long seq) =>
        _db.ExecAdminAsync($"UPDATE message SET expires_at = now() - interval '1 minute' WHERE room_id = '{room.Value}' AND seq = {seq}");

    private Task ClearAsync(RoomId room, MemberId member, long upTo) =>
        _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = {upTo} WHERE room_id = '{room.Value}' AND member_id = '{member.Value}'");
}
