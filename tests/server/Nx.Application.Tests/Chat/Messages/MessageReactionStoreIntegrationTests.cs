// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Testcontainers evidence for reactions: one seq per effective change, rollback otherwise, aggregates, cap, recall, cascade.</summary>
[Trait("Category", "Integration")]
public sealed class MessageReactionStoreIntegrationTests : IAsyncLifetime
{
    private const string Like = "\U0001F44D";
    private const string Heart = "\u2764\uFE0F";
    private const string Laugh = "\U0001F606";

    private SendPathHarness _db = null!;
    private PostgresMessageReactionStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresMessageReactionStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SetReaction_Success_AllocatesExactlyOneSeqAndSetsModSeq()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx1", 2).ConfigureAwait(true);

        MessageReactionResult result = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.Updated, result.Status);
        Assert.Equal(2L, result.Message!.ModSeq);
        Assert.Equal(1L, result.Message.RoomSeq);
        MessageReactionSummary chip = Assert.Single(result.Message.Reactions);
        Assert.Equal(Like, chip.Emoji);
        Assert.Equal(1, chip.Count);
        Assert.False(chip.ReactedByMe);
        Assert.Equal([members[1]], chip.ReactorIds);
        Assert.Equal(2L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(2L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetReaction_SameEmoji_NoOpLeavesLastSeqAndModSeqUnchanged()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx2", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        MessageReactionResult again = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.NoOp, again.Status);
        Assert.Null(again.Message);
        Assert.Equal(2L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(2L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetReaction_DifferentEmoji_ReplacesRowKeepsOneRowPerMember()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx3", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        MessageReactionResult replaced = await _store.SetReactionAsync(organization, room, id, members[1], Heart, _db.Now.AddSeconds(1)).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.Updated, replaced.Status);
        Assert.Equal(3L, replaced.Message!.ModSeq);
        Assert.Equal(Heart, Assert.Single(replaced.Message.Reactions).Emoji);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(Heart, await _db.AdminScalarAsync<string>("SELECT emoji FROM message_reaction WHERE message_id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(3L, await this.LastSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task RemoveReaction_Success_DeletesRowAndBumpsModSeq()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx4", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        MessageReactionResult removed = await _store.RemoveReactionAsync(organization, room, id, members[1], _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.Updated, removed.Status);
        Assert.Equal(3L, removed.Message!.ModSeq);
        Assert.Empty(removed.Message.Reactions);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(3L, await this.LastSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task RemoveReaction_NothingToRemove_LeavesLastSeqUnchanged()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx5", 2).ConfigureAwait(true);

        MessageReactionResult removed = await _store.RemoveReactionAsync(organization, room, id, members[1], _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.NoOp, removed.Status);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetReaction_OnRecalledOrSystemOrExpiredMessage_DeniedAndLastSeqUnchanged()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId recalled) = await this.SeedAsync("rx6", 2).ConfigureAwait(true);
        ChatStoreAppendResult second = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "two")).ConfigureAwait(true);
        ChatStoreAppendResult third = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "three")).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET recalled_at = now() WHERE id = '{recalled.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET kind = 1 WHERE id = '{second.Message!.Id.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET expires_at = '{_db.Now.AddMinutes(-1):yyyy-MM-dd HH:mm:ss+00}' WHERE id = '{third.Message!.Id.Value}'").ConfigureAwait(true);
        long head = await this.LastSeqAsync(room).ConfigureAwait(true);

        foreach (MessageId target in new[] { recalled, second.Message.Id, third.Message.Id })
        {
            MessageReactionResult denied = await _store.SetReactionAsync(organization, room, target, members[1], Like, _db.Now).ConfigureAwait(true);
            Assert.Equal(MessageReactionStatus.NotReactable, denied.Status);
        }

        Assert.Equal(head, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction").ConfigureAwait(true));
    }

    [Fact]
    public async Task SetReaction_OnMessageClearedForCaller_DeniedAndLastSeqUnchanged()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx7", 2).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = 1 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);

        MessageReactionResult denied = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.NotReactable, denied.Status);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task NonMemberOrUnknownMessage_ReturnsNotFoundAndLastSeqUnchanged()
    {
        (OrganizationId organization, RoomId room, _, MessageId id) = await this.SeedAsync("rx7b", 2).ConfigureAwait(true);
        MemberId outsider = await _db.AddMemberAsync(organization, MemberStatus.Active).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.NotFound, (await _store.SetReactionAsync(organization, room, id, outsider, Like, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(MessageReactionStatus.NotFound, (await _store.RemoveReactionAsync(organization, room, MessageId.NewVersion7(), outsider, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Aggregation_CountsPerEmojiAndOrdersByFirstReaction()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx8", 4).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Heart, _db.Now).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[2], Like, _db.Now.AddSeconds(1)).ConfigureAwait(true);
        MessageReactionResult last = await _store.SetReactionAsync(organization, room, id, members[3], Heart, _db.Now.AddSeconds(2)).ConfigureAwait(true);

        IReadOnlyList<MessageReactionSummary> chips = last.Message!.Reactions;

        Assert.Equal(2, chips.Count);
        Assert.Equal(Heart, chips[0].Emoji);
        Assert.Equal(2, chips[0].Count);
        Assert.Equal([members[1], members[3]], chips[0].ReactorIds);
        Assert.Equal(Like, chips[1].Emoji);
        Assert.Equal(1, chips[1].Count);
    }

    [Fact]
    public async Task SyncRoomDelta_ReturnsAggregatesWithReactedByMeForCallerOnly()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx9", 3).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> forA) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 1, 100).ConfigureAwait(true);
        (_, IReadOnlyList<MessageRecord> forB) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[2], 1, 100).ConfigureAwait(true);

        MessageReactionSummary mine = Assert.Single(Assert.Single(forA).Reactions);
        Assert.True(mine.ReactedByMe);
        Assert.Equal(1, mine.Count);
        MessageReactionSummary theirs = Assert.Single(Assert.Single(forB).Reactions);
        Assert.False(theirs.ReactedByMe);
        Assert.Equal([members[1]], theirs.ReactorIds);
    }

    [Fact]
    public async Task GetRoomHistory_ReturnsAggregatesInSinglePageQuery()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId first) = await this.SeedAsync("rx10", 2).ConfigureAwait(true);
        ChatStoreAppendResult second = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "two")).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, first, members[1], Like, _db.Now).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, second.Message!.Id, members[1], Heart, _db.Now).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> page) = await _db.Timeline.GetRoomHistoryBeforeAsync(organization, room, members[1], long.MaxValue, 50).ConfigureAwait(true);

        Assert.Equal(2, page.Count);
        Assert.All(page, m => Assert.True(Assert.Single(m.Reactions).ReactedByMe));
        Assert.Equal(Like, page[0].Reactions[0].Emoji);
        Assert.Equal(Heart, page[1].Reactions[0].Emoji);
    }

    [Fact]
    public void ReactorCap_InBothAggregateQueries_EqualsContractConstant()
    {
        string cap = $"[1:{ReactionEmoji.MaxReactorIds}]";
        Assert.Contains(cap, MessageHydrationSql.ListReactionAggregates, StringComparison.Ordinal);
        Assert.Contains(cap, MessageHydrationSql.ListReactionAggregatesForMessages, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReactorIds_AreCappedAtOneHundredPerChip()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("rx11", 102).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "big")).ConfigureAwait(true);
        MessageId id = sent.Message!.Id;
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at)
            SELECT '{organization.Value}', '{room.Value}', '{id.Value}', member_id, '{Like}', now() + (row_number() OVER ())::int * interval '1 second'
            FROM room_member WHERE room_id = '{room.Value}' AND member_id <> '{members[0].Value}';
            """).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[0], 0, 100).ConfigureAwait(true);

        MessageReactionSummary chip = Assert.Single(Assert.Single(delta).Reactions);
        Assert.Equal(101, chip.Count);
        Assert.Equal(ReactionEmoji.MaxReactorIds, chip.ReactorIds.Count);
        Assert.False(chip.ReactedByMe);
    }

    [Fact]
    public async Task RecallMessage_DeletesReactionsAndTombstoneCarriesNone()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx12", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);
        PostgresMessageMutationStore mutations = new(_db.Runtime);

        MessageMutationResult recalled = await mutations
            .RecallMessageAsync(organization, room, id, members[0], true, false, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.Updated, recalled.Status);
        Assert.Empty(recalled.Message!.Reactions);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", id.Value).ConfigureAwait(true));
        (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 0, 100).ConfigureAwait(true);
        Assert.Empty(Assert.Single(delta).Reactions);
    }

    [Fact]
    public async Task EditMessage_RepublishedSnapshotKeepsCurrentReactions()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx13", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);
        PostgresMessageMutationStore mutations = new(_db.Runtime);

        MessageMutationResult edited = await mutations.EditMessageAsync(organization, room, id, members[0], "edited", _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.Updated, edited.Status);
        MessageReactionSummary chip = Assert.Single(edited.Message!.Reactions);
        Assert.Equal(Like, chip.Emoji);
        Assert.False(chip.ReactedByMe);
        Assert.Equal([members[1]], chip.ReactorIds);
    }

    [Fact]
    public async Task PinMessage_RepublishedSnapshotKeepsCurrentReactions()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx14", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Heart, _db.Now).ConfigureAwait(true);
        PostgresMessagePinStore pins = new(_db.Runtime);

        MessageRecord? pinned = (await pins.SetMessagePinnedAsync(organization, room, id, members[0], true, _db.Now).ConfigureAwait(true))?.Message;

        Assert.Equal(Heart, Assert.Single(pinned!.Reactions).Emoji);
    }

    [Fact]
    public async Task OfflineClient_ReactionChange_ConvergesThroughSyncRoomSinceModSeq()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx15", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Laugh, _db.Now).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[0], 1, 100).ConfigureAwait(true);

        Assert.Equal(2L, await this.LastSeqAsync(room).ConfigureAwait(true));
        MessageRecord row = Assert.Single(delta);
        Assert.Equal(2L, row.ModSeq);
        Assert.Equal(Laugh, Assert.Single(row.Reactions).Emoji);
    }

    [Fact]
    public async Task ConcurrentReactionsFromTwoMembers_BothCommit_SeqsContiguousAndCountsCorrect()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx16", 3).ConfigureAwait(true);

        MessageReactionResult[] results = await Task.WhenAll(
            _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now),
            _store.SetReactionAsync(organization, room, id, members[2], Like, _db.Now.AddSeconds(1))).ConfigureAwait(true);

        Assert.All(results, r => Assert.Equal(MessageReactionStatus.Updated, r.Status));
        Assert.Equal([2L, 3L], [.. results.Select(static r => r.Message!.ModSeq).Order()]);
        Assert.Equal(3L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(3L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(2L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task HardDeleteOfMessage_CascadesReactions()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members, MessageId id) = await this.SeedAsync("rx17", 2).ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organization, room, id, members[1], Like, _db.Now).ConfigureAwait(true);

        await _db.ExecAdminAsync($"DELETE FROM message WHERE id = '{id.Value}'").ConfigureAwait(true);

        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction").ConfigureAwait(true));
    }

    private async Task<(OrganizationId Organization, RoomId Room, List<MemberId> Members, MessageId Message)> SeedAsync(string slug, int memberCount)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, memberCount).ConfigureAwait(false);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(false);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "hello")).ConfigureAwait(false);
        return (organization, room, members, sent.Message!.Id);
    }

    private Task<long> LastSeqAsync(RoomId room) => _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value);
}
