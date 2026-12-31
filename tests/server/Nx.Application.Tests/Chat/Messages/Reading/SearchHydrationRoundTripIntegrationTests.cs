// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>Proves on PostgreSQL that a search page hydrates mentions and reactions in one extra network turn and keys them per room and viewer.</summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class SearchHydrationRoundTripIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresMessageSearchStore _search = null!;
    private PostgresRoomTimelineStore _timeline = null!;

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
        _search = new PostgresMessageSearchStore(_relayed);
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
    public async Task SearchRoom_PageWithMentionsAndReactions_CostsAtMostOneMoreTurnThanEmptyPage()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("sh-room", 4).ConfigureAwait(true);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0], "zebra report", [members[1]]).ConfigureAwait(true);
        await this.ReactAsync(organization, room, message.Id, members[2]).ConfigureAwait(true);

        int emptyTurns = await this.MeasureAsync(() => _search.SearchRoomMessagesAsync(organization, room, members[1], "nomatchxyz", null, null, null, 50)).ConfigureAwait(true);
        int fullTurns = await this.MeasureAsync(() => _search.SearchRoomMessagesAsync(organization, room, members[1], "zebra", null, null, null, 50)).ConfigureAwait(true);

        Assert.True(emptyTurns > 0);
        Assert.True(fullTurns <= emptyTurns + 1, $"empty={emptyTurns} full={fullTurns}");
    }

    [Fact]
    public async Task SearchAllRooms_TwoRooms_CostsAtMostOneMoreTurnThanEmptyPage()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("sh-all", 4).ConfigureAwait(true);
        RoomId roomA = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        RoomId roomB = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        MessageRecord a = await this.AppendAsync(organization, roomA, members[0], "zebra alpha", [members[1]]).ConfigureAwait(true);
        MessageRecord b = await this.AppendAsync(organization, roomB, members[0], "zebra beta", [members[2]]).ConfigureAwait(true);
        await this.ReactAsync(organization, roomA, a.Id, members[2]).ConfigureAwait(true);
        await this.ReactAsync(organization, roomB, b.Id, members[1]).ConfigureAwait(true);

        int emptyTurns = await this.MeasureAsync(() => _search.SearchMessagesAllRoomsAsync(organization, members[1], "nomatchxyz", null, null, null, 50)).ConfigureAwait(true);
        int fullTurns = await this.MeasureAsync(() => _search.SearchMessagesAllRoomsAsync(organization, members[1], "zebra", null, null, null, 50)).ConfigureAwait(true);

        Assert.True(emptyTurns > 0);
        Assert.True(fullTurns <= emptyTurns + 1, $"empty={emptyTurns} full={fullTurns}");
    }

    [Fact]
    public async Task SearchAllRooms_HydratesMentionsAndReactions_PerRoomAndViewer()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("sh-key", 4).ConfigureAwait(true);
        RoomId roomA = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        RoomId roomB = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        MessageRecord a = await this.AppendAsync(organization, roomA, members[0], "zebra alpha", [members[1]]).ConfigureAwait(true);
        MessageRecord b = await this.AppendAsync(organization, roomB, members[0], "zebra beta", [members[2]]).ConfigureAwait(true);
        Assert.Equal(a.RoomSeq, b.RoomSeq);
        await this.ReactAsync(organization, roomA, a.Id, members[3]).ConfigureAwait(true);

        foreach (MemberId viewer in (MemberId[])[members[3], members[1]])
        {
            IReadOnlyList<MessageRecord> rows = await _search.SearchMessagesAllRoomsAsync(organization, viewer, "zebra", null, null, null, 50).ConfigureAwait(true);
            Assert.Equal(2, rows.Count);
            MessageRecord gotA = rows.Single(r => r.RoomId == roomA);
            MessageRecord gotB = rows.Single(r => r.RoomId == roomB);

            Assert.Equal([members[1]], [.. gotA.MentionIds]);
            Assert.Equal([members[2]], [.. gotB.MentionIds]);
            MessageReactionSummary chip = Assert.Single(gotA.Reactions);
            Assert.Equal(1, chip.Count);
            Assert.Equal(viewer == members[3], chip.ReactedByMe);
            Assert.Empty(gotB.Reactions);
        }
    }

    [Fact]
    public async Task SearchRoom_OrganizationIsolation_HydratesNothingFromAnotherOrganization()
    {
        (OrganizationId organizationA, List<MemberId> membersA) = await _harness.SeedOrganizationAsync("sh-isoa", 4).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> membersB) = await _harness.SeedOrganizationAsync("sh-isob", 4).ConfigureAwait(true);
        RoomId roomA = await _harness.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, membersA[0], membersA).ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organizationA, roomA, membersA[0], "zebra secret", [membersA[1]]).ConfigureAwait(true);
        await this.ReactAsync(organizationA, roomA, message.Id, membersA[2]).ConfigureAwait(true);

        IReadOnlyList<MessageRecord> rows = await _search.SearchRoomMessagesAsync(organizationB, roomA, membersB[1], "zebra", null, null, null, 50).ConfigureAwait(true);

        Assert.Empty(rows);
    }

    private async Task<MessageRecord> AppendAsync(OrganizationId organization, RoomId room, MemberId sender, string text, IReadOnlyList<MemberId> mentions)
    {
        ChatStoreAppendResult result = await _timeline.AppendMessageAsync(organization, _harness.Request(room, sender, text, mentions: mentions)).ConfigureAwait(false);
        return result.Message!;
    }

    private Task ReactAsync(OrganizationId organization, RoomId room, MessageId message, MemberId member)
        => _harness.ExecAdminAsync(
            $"INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at) VALUES ('{organization.Value}', '{room.Value}', '{message.Value}', '{member.Value}', '\U0001F44D', now())");

    private async Task<int> MeasureAsync<T>(System.Func<Task<T>> call)
    {
        _ = await call().ConfigureAwait(false);
        _relay.Reset();
        _ = await call().ConfigureAwait(false);
        return _relay.Turns;
    }
}
