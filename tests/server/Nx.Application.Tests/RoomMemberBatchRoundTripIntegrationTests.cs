// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests;

/// <summary>
/// Measures protocol exchanges (Sync + Query messages) (via <see cref="PgTurnCountingRelay"/>) of channel creation, add-members and the batched
/// history clear at two member counts and proves the count does not depend on the number of members.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class RoomMemberBatchRoundTripIntegrationTests : IAsyncLifetime
#pragma warning restore CA1001
{
    private readonly ITestOutputHelper _output;
    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresRoomStore _rooms = null!;
    private PostgresRoomPreferenceStore _prefs = null!;

    public RoomMemberBatchRoundTripIntegrationTests(ITestOutputHelper output) => _output = output;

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
        _prefs = new PostgresRoomPreferenceStore(_relayed);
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
    public async Task CreateChannel_TurnsDoNotDependOnMemberCount()
    {
        (OrganizationId org, List<MemberId> m) = await _harness.SeedOrganizationAsync("rmr1", 60).ConfigureAwait(true);
        await this.WarmUpAsync(org, m[0]).ConfigureAwait(true);

        int small = await this.MeasureCreateAsync(org, m.GetRange(0, 2)).ConfigureAwait(true);
        int large = await this.MeasureCreateAsync(org, m.GetRange(0, 50)).ConfigureAwait(true);

        _output.WriteLine($"MEASURED CreateChannel exchanges: 2 members = {small}, 50 members = {large}");
        Assert.True(small == large, $"MEASURED CreateChannel exchanges: 2 members = {small}, 50 members = {large}");
        Assert.Fail($"PROBE exchanges = {small}");
    }

    [Fact]
    public async Task AddRoomMembers_TurnsDoNotDependOnMemberCount()
    {
        (OrganizationId org, List<MemberId> m) = await _harness.SeedOrganizationAsync("rmr2", 60).ConfigureAwait(true);
        await this.WarmUpAsync(org, m[0]).ConfigureAwait(true);
        RoomId smallRoom = await _harness.CreateChannelAsync(org, RoomKind.PrivateChannel, m[0], [m[0]]).ConfigureAwait(true);
        RoomId largeRoom = await _harness.CreateChannelAsync(org, RoomKind.PrivateChannel, m[0], [m[0]]).ConfigureAwait(true);

        _relay.Reset();
        _ = await _rooms.AddRoomMembersAsync(org, smallRoom, m.GetRange(1, 2), _harness.Now).ConfigureAwait(true);
        int small = _relay.Exchanges;
        _relay.Reset();
        _ = await _rooms.AddRoomMembersAsync(org, largeRoom, m.GetRange(1, 50), _harness.Now).ConfigureAwait(true);
        int large = _relay.Exchanges;

        _output.WriteLine($"MEASURED AddRoomMembers exchanges: 2 members = {small}, 50 members = {large}");
        Assert.True(small == large, $"MEASURED AddRoomMembers exchanges: 2 members = {small}, 50 members = {large}");
        Assert.Fail($"PROBE exchanges = {small}");
    }

    [Fact]
    public async Task ClearRoomHistoryForMembers_TurnsDoNotDependOnMemberCount()
    {
        (OrganizationId org, List<MemberId> m) = await _harness.SeedOrganizationAsync("rmr3", 60).ConfigureAwait(true);
        RoomId room = await _harness.CreateChannelAsync(org, RoomKind.PrivateChannel, m[0], m.GetRange(0, 52)).ConfigureAwait(true);
        _ = await _prefs.ClearRoomHistoryForMembersAsync(org, room, [m[1]], 1).ConfigureAwait(true);

        _relay.Reset();
        _ = await _prefs.ClearRoomHistoryForMembersAsync(org, room, m.GetRange(1, 2), 3).ConfigureAwait(true);
        int small = _relay.Exchanges;
        _relay.Reset();
        _ = await _prefs.ClearRoomHistoryForMembersAsync(org, room, m.GetRange(1, 50), 4).ConfigureAwait(true);
        int large = _relay.Exchanges;

        _output.WriteLine($"MEASURED ClearRoomHistoryForMembers exchanges: 2 members = {small}, 50 members = {large}");
        Assert.True(small == large, $"MEASURED ClearRoomHistoryForMembers exchanges: 2 members = {small}, 50 members = {large}");
        Assert.Fail($"PROBE exchanges = {small}");
    }

    private async Task WarmUpAsync(OrganizationId org, MemberId owner)
        => _ = await _rooms.GetRoomMemberAsync(org, RoomId.NewVersion7(), owner).ConfigureAwait(false);

    private async Task<int> MeasureCreateAsync(OrganizationId org, List<MemberId> members)
    {
        RoomId id = RoomId.NewVersion7();
        RoomRecord room = new()
        {
            OrganizationId = org,
            Id = id,
            Kind = RoomKind.PrivateChannel,
            Name = "rt-" + id.Value.ToString("N"),
            CreatedBy = members[0],
            CreatedAt = _harness.Now,
            PostPolicy = RoomPostPolicy.AllMembers,
            MemberCount = members.Count,
        };
        List<RoomMemberRecord> initial = [];
        foreach (MemberId member in members)
        {
            initial.Add(new RoomMemberRecord
            {
                OrganizationId = org,
                RoomId = id,
                MemberId = member,
                Role = member == members[0] ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = _harness.Now,
            });
        }

        _relay.Reset();
        _ = await _rooms.CreateChannelAsync(org, room, initial).ConfigureAwait(false);
        return _relay.Exchanges;
    }
}
