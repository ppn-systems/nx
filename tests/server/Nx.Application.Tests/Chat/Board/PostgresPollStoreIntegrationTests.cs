// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat.Board;

/// <summary>Testcontainers evidence for polls: organization isolation, concurrent votes, no room sequence, and every way a poll ends.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresPollStoreIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

    private SendPathHarness _db = null!;
    private PostgresPollStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);
        _store = new PostgresPollStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task AnotherOrganization_CannotReadVoteCloseOrListTheVoters()
    {
        Seeded a = await this.SeedAsync("pla", 3).ConfigureAwait(true);
        Seeded b = await this.SeedAsync("plb", 3).ConfigureAwait(true);
        Assert.Equal(PollStoreStatus.Updated, (await this.VoteAsync(b, b.Members[1], 1).ConfigureAwait(true)).Status);

        MemberId intruder = a.Members[0];
        Assert.Equal(PollStoreStatus.NotFound, (await _store.VoteAsync(a.Organization, b.Room, b.Message, intruder, 2, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(PollStoreStatus.NotFound, (await _store.CloseAsync(a.Organization, b.Room, b.Message, intruder, OrganizationRole.Admin, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(PollStoreStatus.NotFound, (await _store.ListVotersAsync(a.Organization, b.Room, intruder, b.Message, 0, Guid.Empty, 50, _db.Now).ConfigureAwait(true)).Status);
        Assert.Empty(await _store.GetPollsAsync(a.Organization, b.Room, intruder, [b.Message], _db.Now).ConfigureAwait(true));
        Assert.Null(await _store.ReadForPushAsync(a.Organization, b.Room, b.Message).ConfigureAwait(true));

        PollRecord unchanged = await this.ReadAsync(b, b.Members[0]).ConfigureAwait(true);
        Assert.Equal([1, 0], unchanged.Counts);
        Assert.Null(unchanged.ClosedAt);
    }

    [Fact]
    public async Task RuntimeRole_SeesOnlyThePollRowsOfItsOrganization()
    {
        Seeded a = await this.SeedAsync("rla", 2).ConfigureAwait(true);
        Seeded b = await this.SeedAsync("rlb", 2).ConfigureAwait(true);
        _ = await this.VoteAsync(a, a.Members[0], 1).ConfigureAwait(true);
        _ = await this.VoteAsync(b, b.Members[0], 1).ConfigureAwait(true);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_db.Runtime, a.Organization, default).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            foreach (string table in new[] { "poll", "poll_vote" })
            {
                using NpgsqlCommand cmd = new($"SELECT DISTINCT organization_id FROM {table}", session.Connection, session.Transaction);
                List<Guid> seen = [];
                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
                await using (reader.ConfigureAwait(true))
                {
                    while (await reader.ReadAsync().ConfigureAwait(true))
                    {
                        seen.Add(reader.GetGuid(0));
                    }
                }

                Assert.Equal([a.Organization.Value], seen);
            }
        }
    }

    [Fact]
    public async Task Vote_TakesNoRoomSequenceAndNotifiesNobody_CloseTakesOneThatSyncReturns()
    {
        Seeded seeded = await this.SeedAsync("seqp", 3).ConfigureAwait(true);
        long lastSeq = await this.LastSeqAsync(seeded.Room).ConfigureAwait(true);
        long outbox = await this.CountAsync("notification_outbox").ConfigureAwait(true);

        _ = await this.VoteAsync(seeded, seeded.Members[1], 1).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[1], 2).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[1], 0).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[2], 1).ConfigureAwait(true);

        Assert.Equal(lastSeq, await this.LastSeqAsync(seeded.Room).ConfigureAwait(true));
        Assert.Equal(lastSeq, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", seeded.Message.Value).ConfigureAwait(true));
        Assert.Equal(outbox, await this.CountAsync("notification_outbox").ConfigureAwait(true));

        PollCloseResult closed = await _store.CloseAsync(seeded.Organization, seeded.Room, seeded.Message, seeded.Members[0], OrganizationRole.Member, _db.Now).ConfigureAwait(true);
        PollCloseResult again = await _store.CloseAsync(seeded.Organization, seeded.Room, seeded.Message, seeded.Members[0], OrganizationRole.Member, _db.Now).ConfigureAwait(true);

        Assert.Equal((PollStoreStatus.Updated, PollStoreStatus.NoOp), (closed.Status, again.Status));
        Assert.Equal(lastSeq + 1, await this.LastSeqAsync(seeded.Room).ConfigureAwait(true));
        (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(seeded.Organization, seeded.Room, seeded.Members[2], lastSeq, 100).ConfigureAwait(true);
        PollRecord synced = Assert.Single(delta).Poll!;
        _ = Assert.NotNull(synced.ClosedAt);
        Assert.Equal(1, synced.ViewerMask);
        Assert.Equal(PollStoreStatus.Closed, (await this.VoteAsync(seeded, seeded.Members[2], 2).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task ParallelChoicesOfOneMember_LeaveOneRowWithOneBit_AndFiftyMembersAtOnceAreAllCounted()
    {
        Seeded seeded = await this.SeedAsync("parp", 50).ConfigureAwait(true);

        _ = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => this.VoteAsync(seeded, seeded.Members[1], 1 << (i % 2))))
            .WaitAsync(s_bound).ConfigureAwait(true);

        Assert.Equal(1L, await this.CountAsync("poll_vote").ConfigureAwait(true));
        Assert.True(await _db.AdminScalarAsync<int>("SELECT option_mask FROM poll_vote").ConfigureAwait(true) is 1 or 2);

        _ = await Task.WhenAll(seeded.Members.Select(m => this.VoteAsync(seeded, m, 1))).WaitAsync(s_bound).ConfigureAwait(true);

        PollRecord poll = await this.ReadAsync(seeded, seeded.Members[0]).ConfigureAwait(true);
        Assert.Equal(50, poll.VoterCount);
        Assert.Equal([50, 0], poll.Counts);
    }

    [Fact]
    public async Task NoVoteIsAccepted_AfterAConcurrentCloseCommitted()
    {
        Seeded seeded = await this.SeedAsync("clop", 30).ConfigureAwait(true);

        Task<PollVoteResult>[] votes = [.. seeded.Members.Select(m => this.VoteAsync(seeded, m, 1))];
        Task<PollCloseResult> close = _store.CloseAsync(seeded.Organization, seeded.Room, seeded.Message, seeded.Members[0], OrganizationRole.Member, _db.Now);
        PollVoteResult[] results = await Task.WhenAll(votes).WaitAsync(s_bound).ConfigureAwait(true);
        PollRecord atClose = (await close.WaitAsync(s_bound).ConfigureAwait(true)).Message!.Poll!;

        // What was counted when the poll closed is what it counts for good, and every accepted vote is in it.
        PollRecord after = await this.ReadAsync(seeded, seeded.Members[0]).ConfigureAwait(true);
        Assert.Equal(atClose.Counts, after.Counts);
        Assert.Equal(results.Count(static r => r.Status == PollStoreStatus.Updated), after.VoterCount);
        Assert.All(results, static r => Assert.True(r.Status is PollStoreStatus.Updated or PollStoreStatus.Closed));
    }

    [Fact]
    public async Task Recall_AlsoUnderConcurrentVotes_LeavesNoPollRow()
    {
        Seeded seeded = await this.SeedAsync("recp", 30).ConfigureAwait(true);
        PostgresMessageMutationStore mutations = new(_db.Runtime);

        Task<PollVoteResult>[] votes = [.. seeded.Members.Select(m => this.VoteAsync(seeded, m, 1))];
        Task<MessageMutationResult> recall = mutations.RecallMessageAsync(seeded.Organization, seeded.Room, seeded.Message, seeded.Members[0], true, false, TimeSpan.FromDays(1), _db.Now);
        _ = await Task.WhenAll(votes).WaitAsync(s_bound).ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.Updated, (await recall.WaitAsync(s_bound).ConfigureAwait(true)).Status);

        Assert.Equal(0L, await this.CountAsync("poll").ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("poll_vote").ConfigureAwait(true));
        Assert.Equal(PollStoreStatus.NotFound, (await this.VoteAsync(seeded, seeded.Members[1], 1).ConfigureAwait(true)).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetentionTombstones_DeleteThePoll(bool cleared)
    {
        Seeded seeded = await this.SeedAsync("retp", 2).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[1], 1).ConfigureAwait(true);
        PostgresRetentionStore retention = new(_db.Runtime);
        await this.ExpireAndClearAsync().ConfigureAwait(true);

        _ = cleared
            ? await retention.TombstoneClearedMessagesAsync(seeded.Organization, seeded.Room, 0, 100, _db.Now, 100).ConfigureAwait(true)
            : await retention.TombstoneExpiredMessagesAsync(seeded.Organization, _db.Now.AddDays(1), _db.Now.AddDays(2), 100).ConfigureAwait(true);

        Assert.Equal(0L, await this.CountAsync("poll").ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("poll_vote").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("room")]
    [InlineData("organization")]
    public async Task LegalHold_KeepsThePoll(string held)
    {
        Seeded seeded = await this.SeedAsync("holdp", 2).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[1], 1).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE {held} SET legal_hold = true").ConfigureAwait(true);
        await this.ExpireAndClearAsync().ConfigureAwait(true);

        _ = await new PostgresRetentionStore(_db.Runtime)
            .TombstoneExpiredMessagesAsync(seeded.Organization, _db.Now.AddDays(1), _db.Now.AddDays(2), 100).ConfigureAwait(true);

        Assert.Equal(1L, await this.CountAsync("poll").ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync("poll_vote").ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_DeletesTheMembersVotesInBatches_AndTheExportLeavesOutAnonymousVotes()
    {
        Seeded seeded = await this.SeedAsync("eras", 3).ConfigureAwait(true);
        RoomId other = await _db.CreateChannelAsync(seeded.Organization, RoomKind.PrivateChannel, seeded.Members[1], seeded.Members).ConfigureAwait(true);
        MessageId anonymous = await this.PollAsync(seeded.Organization, other, seeded.Members[1], anonymous: true).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[1], 2).ConfigureAwait(true);
        _ = await _store.VoteAsync(seeded.Organization, other, anonymous, seeded.Members[1], 1, _db.Now).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[2], 1).ConfigureAwait(true);

        IReadOnlyList<DataSubjectExportPollVote> votes = await _db.Identity.DataSubjects.Exports
            .ListExportPollVotesAsync(seeded.Organization, seeded.Members[1]).ConfigureAwait(true);
        IReadOnlyList<DataSubjectExportPoll> created = await _db.Identity.DataSubjects.Exports
            .ListExportPollsAsync(seeded.Organization, seeded.Members[1]).ConfigureAwait(true);

        DataSubjectExportPollVote named = Assert.Single(votes);
        Assert.Equal((seeded.Room.Value, seeded.Message.Value), (named.RoomId, named.MessageId));
        Assert.Equal(["Cơm"], named.ChosenOptions);
        Assert.Equal(anonymous.Value, Assert.Single(created).MessageId);

        while (await _db.Identity.DataSubjects.Erasure.DeleteMemberRelationsBatchAsync(seeded.Organization, seeded.Members[1], 1).ConfigureAwait(true) > 0)
        {
        }

        Assert.Equal(1L, await this.CountAsync("poll_vote").ConfigureAwait(true));
        Assert.Equal(2L, await this.CountAsync("poll").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("joinedWithoutHistory")]
    [InlineData("cleared")]
    [InlineData("hidden")]
    [InlineData("expired")]
    [InlineData("recalled")]
    public async Task AMemberWhoMayNotSeeTheMessage_CannotReadItsPollVoteOrListTheVoters(string why)
    {
        Seeded seeded = await this.SeedAsync("visp", 3).ConfigureAwait(true);
        Assert.Equal(PollStoreStatus.Updated, (await this.VoteAsync(seeded, seeded.Members[2], 1).ConfigureAwait(true)).Status);
        MemberId reader = seeded.Members[1];
        _ = Assert.Single(await _store.GetPollsAsync(seeded.Organization, seeded.Room, reader, [seeded.Message], _db.Now).ConfigureAwait(true));
        PostgresRoomPreferenceStore preferences = new(_db.Runtime);
        long lastSeq = await this.LastSeqAsync(seeded.Room).ConfigureAwait(true);

        switch (why)
        {
            case "joinedWithoutHistory":
                await _db.ExecAdminAsync("UPDATE room SET allow_new_member_history = false").ConfigureAwait(true);
                reader = await _db.AddMemberAsync(seeded.Organization, MemberStatus.Active).ConfigureAwait(true);
                _ = await _db.Rooms.AddRoomMembersAsync(seeded.Organization, seeded.Room, [reader], _db.Now).ConfigureAwait(true);
                break;
            case "cleared":
                _ = await preferences.ClearRoomHistoryAsync(seeded.Organization, seeded.Room, reader, lastSeq).ConfigureAwait(true);
                break;
            case "hidden":
                _ = await preferences.HideMessageForMemberAsync(seeded.Organization, seeded.Room, reader, seeded.Message, _db.Now).ConfigureAwait(true);
                break;
            case "expired":
                await _db.ExecAdminAsync("UPDATE message SET expires_at = '2000-01-01+00'").ConfigureAwait(true);
                break;
            default:
                // The mark alone, with the poll row still there: the statements must not rely on a recall deleting it.
                await _db.ExecAdminAsync("UPDATE message SET recalled_at = now()").ConfigureAwait(true);
                break;
        }

        Assert.Empty(await _store.GetPollsAsync(seeded.Organization, seeded.Room, reader, [seeded.Message], _db.Now).ConfigureAwait(true));
        Assert.Equal(PollStoreStatus.NotFound, (await this.VoteAsync(seeded, reader, 1).ConfigureAwait(true)).Status);
        Assert.Equal(PollStoreStatus.NotFound, (await _store.ListVotersAsync(seeded.Organization, seeded.Room, reader, seeded.Message, 0, Guid.Empty, 50, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(1L, await this.CountAsync("poll_vote").ConfigureAwait(true));
    }

    [Fact]
    public async Task ThePushIsKeptFromWhoeverHidOrClearedTheMessage()
    {
        Seeded seeded = await this.SeedAsync("pushp", 4).ConfigureAwait(true);
        PostgresRoomPreferenceStore preferences = new(_db.Runtime);
        long lastSeq = await this.LastSeqAsync(seeded.Room).ConfigureAwait(true);
        _ = await preferences.HideMessageForMemberAsync(seeded.Organization, seeded.Room, seeded.Members[1], seeded.Message, _db.Now).ConfigureAwait(true);
        _ = await preferences.ClearRoomHistoryAsync(seeded.Organization, seeded.Room, seeded.Members[2], lastSeq).ConfigureAwait(true);

        PollSnapshot? pushed = await _store.ReadForPushAsync(seeded.Organization, seeded.Room, seeded.Message).ConfigureAwait(true);

        Assert.Equal(
            new[] { seeded.Members[1].Value, seeded.Members[2].Value }.Order(),
            pushed!.HiddenFrom.MemberIds.Select(static m => m.Value).Order());
    }

    [Fact]
    public async Task ASearchPageAndAnOverseePage_CarryThePoll()
    {
        Seeded seeded = await this.SeedAsync("pagep", 2).ConfigureAwait(true);
        _ = await this.VoteAsync(seeded, seeded.Members[1], 2).ConfigureAwait(true);

        IReadOnlyList<MessageRecord> found = await new PostgresMessageSearchStore(_db.Runtime)
            .SearchRoomMessagesAsync(seeded.Organization, seeded.Room, seeded.Members[1], "Ăn gì", null, null, null, 20).ConfigureAwait(true);
        MemberId overseer = await _db.AddMemberAsync(seeded.Organization, MemberStatus.Active).ConfigureAwait(true);
        OverseeReadOutcome overseen = await new PostgresRoomOverseeStore(_db.Runtime)
            .ReadOverseeHistoryAsync(seeded.Organization, overseer, seeded.Room, long.MaxValue, 20, _db.Now).ConfigureAwait(true);

        PollRecord searched = Assert.Single(found).Poll!;
        Assert.Equal([0, 1], searched.Counts);
        Assert.Equal(2, searched.ViewerMask);
        PollRecord read = Assert.Single(overseen.Messages, m => m.Id == seeded.Message).Poll!;
        Assert.Equal([0, 1], read.Counts);
        Assert.Equal(0, read.ViewerMask);
    }

    [Fact]
    public async Task ACreateRetriedAfterItsEndTime_AnswersWithThePoll_AndAPastEndIsRefused()
    {
        Seeded seeded = await this.SeedAsync("endp", 2).ConfigureAwait(true);
        PollDraft draft = new(["Phở", "Cơm"], false, false, _db.Now.AddMinutes(1));
        Guid clientMessageId = Guid.CreateVersion7();
        ChatStoreAppendResult first = await _db.Timeline.AppendMessageAsync(
            seeded.Organization,
            _db.Request(seeded.Room, seeded.Members[0], "Ăn gì?", clientMessageId) with { Poll = draft }).ConfigureAwait(true);
        _db.Time.Advance(TimeSpan.FromHours(1));

        ChatStoreAppendResult retried = await _db.Timeline.AppendMessageAsync(
            seeded.Organization,
            _db.Request(seeded.Room, seeded.Members[0], "Ăn gì?", clientMessageId) with { Poll = draft }).ConfigureAwait(true);
        ChatStoreAppendResult late = await _db.Timeline.AppendMessageAsync(
            seeded.Organization,
            _db.Request(seeded.Room, seeded.Members[0], "Ăn gì?") with { Poll = draft }).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Duplicate, retried.Status);
        Assert.Equal(first.Message!.Id, retried.Message!.Id);
        Assert.Equal(["Phở", "Cơm"], retried.Message.Poll!.Options);
        Assert.Equal(ChatStoreAppendStatus.PollEndInPast, late.Status);
    }

    [Fact]
    public async Task AVoteThatWaitedForThePollWhileTheMemberWasErased_IsRefused()
    {
        Seeded seeded = await this.SeedAsync("gonep", 3).ConfigureAwait(true);
        MemberId leaving = seeded.Members[1];
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction held = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (held.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new("SELECT 1 FROM poll FOR UPDATE", holder, held))
                {
                    _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);
                }

                Task<PollVoteResult> vote = this.VoteAsync(seeded, leaving, 1);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);

                _ = await _db.Identity.DataSubjects.Erasure.ScrubMemberAsync(seeded.Organization, leaving, _db.Now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted)
                    .WaitAsync(s_bound).ConfigureAwait(true);
                while (await _db.Identity.DataSubjects.Erasure.DeleteMemberRelationsBatchAsync(seeded.Organization, leaving, 100).ConfigureAwait(true) > 0)
                {
                }

                await held.RollbackAsync().ConfigureAwait(true);
                Assert.Equal(PollStoreStatus.NotFound, (await vote.WaitAsync(s_bound).ConfigureAwait(true)).Status);
            }
        }

        Assert.Equal(0L, await this.CountAsync("poll_vote").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnErasureThatMeetsAVoteInFlight_WaitsForIt_AndThenDeletesTheVote()
    {
        Seeded seeded = await this.SeedAsync("waitp", 3).ConfigureAwait(true);
        MemberId leaving = seeded.Members[1];
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction held = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (held.ConfigureAwait(true))
            {
                // Reads pass; the vote stops at its write, after it has read the member.
                using (NpgsqlCommand hold = new("LOCK TABLE poll_vote IN SHARE MODE", holder, held))
                {
                    _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                Task<PollVoteResult> vote = this.VoteAsync(seeded, leaving, 1);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                Task<DataSubjectMemberScrub> scrub = _db.Identity.DataSubjects.Erasure.ScrubMemberAsync(seeded.Organization, leaving, _db.Now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                Assert.False(scrub.IsCompleted);

                await held.RollbackAsync().ConfigureAwait(true);
                Assert.Equal(PollStoreStatus.Updated, (await vote.WaitAsync(s_bound).ConfigureAwait(true)).Status);
                _ = await scrub.WaitAsync(s_bound).ConfigureAwait(true);
            }
        }

        while (await _db.Identity.DataSubjects.Erasure.DeleteMemberRelationsBatchAsync(seeded.Organization, leaving, 100).ConfigureAwait(true) > 0)
        {
        }

        Assert.Equal(0L, await this.CountAsync("poll_vote").ConfigureAwait(true));
    }

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource bound = new(s_bound);
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND datname = current_database()").ConfigureAwait(false) < count)
        {
            await Task.Delay(20, bound.Token).ConfigureAwait(false);
        }
    }

    // What makes both tombstone sweeps take a message: an end that passed, and a history every member has cleared.
    private Task ExpireAndClearAsync()
        => _db.ExecAdminAsync(
            "UPDATE message SET expires_at = '2026-01-01+00';"
            + "UPDATE room SET allow_new_member_history = false;"
            + "UPDATE room_member SET cleared_before_seq = 100");

    private async Task<Seeded> SeedAsync(string slug, int memberCount)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, memberCount).ConfigureAwait(false);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(false);
        MessageId message = await this.PollAsync(organization, room, members[0], anonymous: false).ConfigureAwait(false);
        return new Seeded(organization, room, members, message);
    }

    private async Task<MessageId> PollAsync(OrganizationId organization, RoomId room, MemberId author, bool anonymous)
    {
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(
            organization,
            _db.Request(room, author, "Ăn gì?") with { Poll = new PollDraft(["Phở", "Cơm"], false, anonymous, null) }).ConfigureAwait(false);
        return sent.Message!.Id;
    }

    private Task<PollVoteResult> VoteAsync(Seeded seeded, MemberId member, int mask)
        => _store.VoteAsync(seeded.Organization, seeded.Room, seeded.Message, member, mask, _db.Now);

    private async Task<PollRecord> ReadAsync(Seeded seeded, MemberId viewer)
        => Assert.Single(await _store.GetPollsAsync(seeded.Organization, seeded.Room, viewer, [seeded.Message], _db.Now).ConfigureAwait(false)).Poll;

    private Task<long> LastSeqAsync(RoomId room) => _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value);

    private Task<long> CountAsync(string table) => _db.AdminScalarAsync<long>($"SELECT count(*) FROM {table}");

    private sealed record Seeded(OrganizationId Organization, RoomId Room, List<MemberId> Members, MessageId Message);
}
