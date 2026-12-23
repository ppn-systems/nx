// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests;

/// <summary>
/// Proves on PostgreSQL, relative to the already deferred <c>GetRoomAsync</c>, that the member reads and an empty room sync no
/// longer pay the extra pin round trip of a non-deferred session open.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class ChatReadPathRoundTripIntegrationTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresRoomStore _rooms = null!;
    private PostgresRoomAccessStore _access = null!;
    private PostgresRoomTimelineStore _timeline = null!;

    public ChatReadPathRoundTripIntegrationTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();

        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
        _rooms = new PostgresRoomStore(_relayed);
        _access = new PostgresRoomAccessStore(_relayed);
        _timeline = new PostgresRoomTimelineStore(_relayed);
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task GetRoomMember_Turns_EqualGetRoomTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("rp-gm").ConfigureAwait(true);

        int roomTurns = await this.MeasureAsync(() => _rooms.GetRoomAsync(organization, room)).ConfigureAwait(true);
        int memberTurns = await this.MeasureAsync(() => _rooms.GetRoomMemberAsync(organization, room, members[1])).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {roomTurns}, GetRoomMember = {memberTurns}");

        Assert.True(roomTurns > 0);
        Assert.Equal(roomTurns, memberTurns);
    }

    [Fact]
    public async Task GetRoomWithMembership_TakesOneTurn_LikeGetRoom()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("rp-wm").ConfigureAwait(true);

        int roomTurns = await this.MeasureAsync(() => _rooms.GetRoomAsync(organization, room)).ConfigureAwait(true);
        int memberTurns = await this.MeasureAsync(() => _rooms.GetRoomMemberAsync(organization, room, members[1])).ConfigureAwait(true);
        int withMembershipTurns = await this.MeasureAsync(() => _access.GetRoomWithMembershipAsync(organization, room, members[1])).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {roomTurns}, GetRoomMember = {memberTurns}, GetRoomWithMembership = {withMembershipTurns}");

        Assert.True(roomTurns > 0);
        Assert.Equal(roomTurns, withMembershipTurns);
        Assert.True(roomTurns + memberTurns > withMembershipTurns);
    }

    [Fact]
    public async Task GetRoomWithMembership_Member_ReturnsRoomAndMembership()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("rp-wmm").ConfigureAwait(true);

        RoomWithMembership? result = await _access.GetRoomWithMembershipAsync(organization, room, members[1]).ConfigureAwait(true);

        Assert.NotNull(result);
        Assert.Equal(room, result.Room.Id);
        Assert.NotNull(result.Membership);
        Assert.Equal(members[1], result.Membership.MemberId);
        Assert.Equal(room, result.Membership.RoomId);
    }

    [Fact]
    public async Task GetRoomWithMembership_NonMember_ReturnsRoomAndNullMembership()
    {
        (OrganizationId organization, List<MemberId> pool) = await _harness.SeedOrganizationAsync("rp-wmn", 3).ConfigureAwait(true);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], [pool[0], pool[1]]).ConfigureAwait(true);

        RoomWithMembership? result = await _access.GetRoomWithMembershipAsync(organization, room, pool[2]).ConfigureAwait(true);

        Assert.NotNull(result);
        Assert.Equal(room, result.Room.Id);
        Assert.Null(result.Membership);
    }

    [Fact]
    public async Task GetRoomWithMembership_OtherOrganization_ReturnsNull()
    {
        (OrganizationId organization, RoomId room, List<MemberId> _) = await this.SeedAsync("rp-wma").ConfigureAwait(true);
        (OrganizationId other, List<MemberId> otherPool) = await _harness.SeedOrganizationAsync("rp-wmb", 1).ConfigureAwait(true);
        Assert.NotEqual(organization, other);

        RoomWithMembership? result = await _access.GetRoomWithMembershipAsync(other, room, otherPool[0]).ConfigureAwait(true);

        Assert.Null(result);
    }

    [Fact]
    public async Task ListRoomMembers_Turns_EqualGetRoomTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> _) = await this.SeedAsync("rp-lm").ConfigureAwait(true);

        int roomTurns = await this.MeasureAsync(() => _rooms.GetRoomAsync(organization, room)).ConfigureAwait(true);
        int listTurns = await this.MeasureAsync(() => _rooms.ListRoomMembersAsync(organization, room)).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {roomTurns}, ListRoomMembers = {listTurns}");

        Assert.True(roomTurns > 0);
        Assert.Equal(roomTurns, listTurns);
    }

    [Fact]
    public async Task SyncRoomDelta_EmptyDelta_Turns_AtMostGetRoomTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("rp-sd").ConfigureAwait(true);

        int roomTurns = await this.MeasureAsync(() => _rooms.GetRoomAsync(organization, room)).ConfigureAwait(true);
        int syncTurns = await this.MeasureAsync(() => _timeline.SyncRoomDeltaAsync(organization, room, members[1], 0L, 50)).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {roomTurns}, empty SyncRoomDelta = {syncTurns}");

        Assert.True(roomTurns > 0);
        Assert.True(syncTurns <= roomTurns, $"empty sync took {syncTurns} turns, GetRoom took {roomTurns}");
    }

    [Fact]
    public async Task HistoryPage_MentionsAndReactions_CostSameTurnsAsMentionsOnly()
    {
        (OrganizationId organization, RoomId mentionsOnly, List<MemberId> members) = await this.SeedAsync("rp-hb").ConfigureAwait(true);
        RoomId both = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        // Every message of the baseline room is recalled, so no reaction statement is sent for it (mentions-only page).
        MessageRecord recalled = await this.AppendAsync(organization, mentionsOnly, members[0], [members[1]]).ConfigureAwait(true);
        await _harness.ExecAdminAsync($"UPDATE message SET recalled_at = now() WHERE id = '{recalled.Id.Value}'").ConfigureAwait(true);
        MessageRecord b = await this.AppendAsync(organization, both, members[0], [members[1]]).ConfigureAwait(true);
        await this.ReactAsync(organization, both, b.Id, members[2]).ConfigureAwait(true);

        int mentionsTurns = await this.MeasureAsync(() => _timeline.GetRoomHistoryBeforeAsync(organization, mentionsOnly, members[1], long.MaxValue, 50)).ConfigureAwait(true);
        int bothTurns = await this.MeasureAsync(() => _timeline.GetRoomHistoryBeforeAsync(organization, both, members[1], long.MaxValue, 50)).ConfigureAwait(true);
        _output.WriteLine($"turns: history mentions-only = {mentionsTurns}, history mentions+reactions = {bothTurns}");

        Assert.True(mentionsTurns > 0);
        Assert.Equal(mentionsTurns, bothTurns);
    }

    [Fact]
    public async Task SyncRoomDelta_NonEmptyPage_TurnsAtMostEmptyPlusOne()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("rp-sn").ConfigureAwait(true);
        RoomId empty = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        MessageRecord m = await this.AppendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        await this.ReactAsync(organization, room, m.Id, members[2]).ConfigureAwait(true);

        int emptyTurns = await this.MeasureAsync(() => _timeline.SyncRoomDeltaAsync(organization, empty, members[1], 0L, 50)).ConfigureAwait(true);
        int fullTurns = await this.MeasureAsync(() => _timeline.SyncRoomDeltaAsync(organization, room, members[1], 0L, 50)).ConfigureAwait(true);
        _output.WriteLine($"turns: empty sync = {emptyTurns}, non-empty sync = {fullTurns}");

        Assert.True(emptyTurns > 0);
        Assert.True(fullTurns <= emptyTurns + 1, $"non-empty sync took {fullTurns} turns, empty took {emptyTurns}");
    }

    [Fact]
    public async Task ReadAndHistoryWrites_AddNoTurnForTheirLocks()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("rp-mr").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0], [members[1]]).ConfigureAwait(true);
        PostgresRoomPreferenceStore preferences = new(_relayed);

        int writeTurns = await this.MeasureAsync(() => preferences.SetRoomNotifyLevelAsync(organization, room, members[1], NotifyLevel.All)).ConfigureAwait(true);
        int readTurns = await this.MeasureAsync(() => _timeline.MarkRoomReadAsync(organization, room, members[1], 1L)).ConfigureAwait(true);
        int clearTurns = await this.MeasureAsync(() => preferences.ClearRoomHistoryAsync(organization, room, members[1], 1L)).ConfigureAwait(true);
        int hideTurns = await this.MeasureAsync(() => preferences.HideMessageForMemberAsync(organization, room, members[1], message.Id, _harness.Now)).ConfigureAwait(true);
        _output.WriteLine($"turns: notify level = {writeTurns}, mark read = {readTurns}, clear = {clearTurns}, hide = {hideTurns}");

        Assert.True(writeTurns > 0);
        Assert.Equal(writeTurns, readTurns);
        Assert.Equal(writeTurns, clearTurns);

        // Hide sends its recount after the locks, as before the message lock joined them.
        Assert.Equal(writeTurns + 1, hideTurns);
    }

    [Fact]
    public async Task HistoryPage_HydratesMentionsAndReactions_Identically()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("rp-id").ConfigureAwait(true);
        MemberId viewer = members[1];
        MemberId other = members[2];

        MessageRecord recalled = await this.AppendAsync(organization, room, members[0], [members[2]]).ConfigureAwait(true);
        MessageRecord live = await this.AppendAsync(organization, room, members[0], [members[3], members[2]]).ConfigureAwait(true);
        MessageRecord plain = await this.AppendAsync(organization, room, members[0], []).ConfigureAwait(true);
        await this.ReactAsync(organization, room, recalled.Id, viewer).ConfigureAwait(true);
        await this.ReactAsync(organization, room, live.Id, viewer).ConfigureAwait(true);
        await this.ReactAsync(organization, room, live.Id, members[3]).ConfigureAwait(true);
        await _harness.ExecAdminAsync($"UPDATE message SET recalled_at = now() WHERE id = '{recalled.Id.Value}'").ConfigureAwait(true);

        List<MemberId> expectedMentions = [.. new[] { members[3], members[2] }.OrderBy(x => x.Value)];

        foreach (MemberId who in new[] { viewer, other })
        {
            (bool _, IReadOnlyList<MessageRecord> history) = await _timeline.GetRoomHistoryBeforeAsync(organization, room, who, long.MaxValue, 50).ConfigureAwait(true);
            (bool _, IReadOnlyList<MessageRecord> sync) = await _timeline.SyncRoomDeltaAsync(organization, room, who, 0L, 50).ConfigureAwait(true);

            foreach (IReadOnlyList<MessageRecord> page in new[] { history, sync })
            {
                MessageRecord gotRecalled = page.Single(x => x.Id == recalled.Id);
                MessageRecord gotLive = page.Single(x => x.Id == live.Id);
                MessageRecord gotPlain = page.Single(x => x.Id == plain.Id);

                Assert.Empty(gotRecalled.MentionIds);
                Assert.Empty(gotRecalled.Reactions);
                Assert.Equal(expectedMentions, [.. gotLive.MentionIds.OrderBy(x => x.Value)]);
                MessageReactionSummary chip = Assert.Single(gotLive.Reactions);
                Assert.Equal(2, chip.Count);
                Assert.Equal(who == viewer, chip.ReactedByMe);
                Assert.Empty(gotPlain.MentionIds);
                Assert.Empty(gotPlain.Reactions);
            }
        }
    }

    private async Task<MessageRecord> AppendAsync(OrganizationId organization, RoomId room, MemberId sender, IReadOnlyList<MemberId> mentions)
    {
        ChatStoreAppendResult result = await _timeline.AppendMessageAsync(organization, _harness.Request(room, sender, "hello", mentions: mentions)).ConfigureAwait(false);
        return result.Message!;
    }

    private Task ReactAsync(OrganizationId organization, RoomId room, MessageId message, MemberId member)
        => _harness.ExecAdminAsync(
            $"INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at) VALUES ('{organization.Value}', '{room.Value}', '{message.Value}', '{member.Value}', '\U0001F44D', now())");

    private async Task<(OrganizationId Organization, RoomId Room, List<MemberId> Members)> SeedAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> pool) = await _harness.SeedOrganizationAsync(slug, 4).ConfigureAwait(false);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], pool).ConfigureAwait(false);
        return (organization, room, pool);
    }

    private async Task<int> MeasureAsync<T>(System.Func<Task<T>> call)
    {
        _ = await call().ConfigureAwait(false);
        _relay.Reset();
        _ = await call().ConfigureAwait(false);
        return _relay.Turns;
    }
}
