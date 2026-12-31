// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>
/// Measures protocol exchanges (Sync + Query messages) (via <see cref="PgTurnCountingRelay"/>) of channel creation and add-members at two member
/// counts and proves the count does not depend on the number of members.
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
        (OrganizationId organization, List<MemberId> m) = await _harness.SeedOrganizationAsync("rmr1", 60).ConfigureAwait(true);
        await this.WarmUpAsync(organization, m[0]).ConfigureAwait(true);

        int small = await this.MeasureCreateAsync(organization, m.GetRange(0, 2)).ConfigureAwait(true);
        int large = await this.MeasureCreateAsync(organization, m.GetRange(0, 50)).ConfigureAwait(true);

        _output.WriteLine($"MEASURED CreateChannel exchanges: 2 members = {small}, 50 members = {large}");
        Assert.True(small == large, $"MEASURED CreateChannel exchanges: 2 members = {small}, 50 members = {large}");
        Assert.Equal(5, small);
    }

    [Fact]
    public async Task AddRoomMembers_TurnsDoNotDependOnMemberCount()
    {
        (OrganizationId organization, List<MemberId> m) = await _harness.SeedOrganizationAsync("rmr2", 60).ConfigureAwait(true);
        await this.WarmUpAsync(organization, m[0]).ConfigureAwait(true);
        RoomId smallRoom = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], [m[0]]).ConfigureAwait(true);
        RoomId largeRoom = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], [m[0]]).ConfigureAwait(true);

        _relay.Reset();
        _ = await _rooms.AddRoomMembersAsync(organization, smallRoom, m.GetRange(1, 2), _harness.Now).ConfigureAwait(true);
        int small = _relay.Exchanges;
        _relay.Reset();
        _ = await _rooms.AddRoomMembersAsync(organization, largeRoom, m.GetRange(1, 50), _harness.Now).ConfigureAwait(true);
        int large = _relay.Exchanges;

        _output.WriteLine($"MEASURED AddRoomMembers exchanges: 2 members = {small}, 50 members = {large}");
        Assert.True(small == large, $"MEASURED AddRoomMembers exchanges: 2 members = {small}, 50 members = {large}");
        Assert.Equal(7, small);
    }

    private async Task WarmUpAsync(OrganizationId organization, MemberId owner)
        => _ = await _rooms.GetRoomMemberAsync(organization, RoomId.NewVersion7(), owner).ConfigureAwait(false);

    private async Task<int> MeasureCreateAsync(OrganizationId organization, List<MemberId> members)
    {
        RoomId id = RoomId.NewVersion7();
        RoomRecord room = new()
        {
            OrganizationId = organization,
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
                OrganizationId = organization,
                RoomId = id,
                MemberId = member,
                Role = member == members[0] ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = _harness.Now,
            });
        }

        _relay.Reset();
        _ = await _rooms.CreateChannelAsync(organization, room, initial).ConfigureAwait(false);
        return _relay.Exchanges;
    }
}
