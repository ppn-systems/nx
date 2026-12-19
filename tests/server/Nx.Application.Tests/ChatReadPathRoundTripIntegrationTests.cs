// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Chat;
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
