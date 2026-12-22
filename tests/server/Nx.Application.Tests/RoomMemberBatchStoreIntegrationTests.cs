// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Set-based room member insert and batched history clear against the real schema and forced RLS.</summary>
[Trait("Category", "Integration")]
public sealed class RoomMemberBatchStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task CreateChannel_TwoHundredOneMembers_PersistsEveryRowWithExpectedValues()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("rmb1", 201).ConfigureAwait(true);

        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        Assert.Equal(201, await _db.AdminScalarAsync<int>("SELECT member_count FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(201L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND role = 3 AND member_id = $2", room.Value, members[0].Value).ConfigureAwait(true));
        Assert.Equal(200L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND role = 1", room.Value).ConfigureAwait(true));
        Assert.Equal(
            0L,
            await _db.AdminScalarAsync<long>(
                "SELECT count(*) FROM room_member WHERE room_id = $1 AND (joined_seq <> 0 OR last_read_seq <> 0 OR cleared_before_seq <> 0 OR notify_level <> 0)",
                room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AddRoomMembers_MixOfNewAndExisting_ReturnsNewIdsInInputOrder_AndBumpsMemberCountByAddedOnly()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("rmb2", 6).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], [m[0], m[1]]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET last_seq = 5 WHERE id = '{room.Value}'").ConfigureAwait(true);

        IReadOnlyList<MemberId> added = await _db.Rooms
            .AddRoomMembersAsync(organization, room, [m[5], m[1], m[3], m[4]], _db.Now)
            .ConfigureAwait(true);

        Assert.Equal([m[5], m[3], m[4]], added);
        Assert.Equal(5, await _db.AdminScalarAsync<int>("SELECT member_count FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(5L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(
            3L,
            await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND joined_seq = 5 AND role = 1 AND last_read_seq = 0", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AddRoomMembers_InactiveOrForeignOrganizationMember_FailsClosed()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("rmb3a", 3).ConfigureAwait(true);
        (OrganizationId _, List<MemberId> foreign) = await _db.SeedOrganizationAsync("rmb3b", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], [m[0]]).ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<PostgresException>(() => _db.Rooms.AddRoomMembersAsync(organization, room, [m[1], foreign[0], m[2]], _db.Now)).ConfigureAwait(true);

        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(1, await _db.AdminScalarAsync<int>("SELECT member_count FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE member_id = $1", foreign[0].Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AddRoomMembers_ConcurrentOverlappingRequests_NeverDoubleCountMembers()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("rmb4", 8).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], [m[0]]).ConfigureAwait(true);

        Task<IReadOnlyList<MemberId>> first = _db.Rooms.AddRoomMembersAsync(organization, room, [m[1], m[2], m[3], m[4], m[5]], _db.Now);
        Task<IReadOnlyList<MemberId>> second = _db.Rooms.AddRoomMembersAsync(organization, room, [m[3], m[4], m[5], m[6], m[7]], _db.Now);
        IReadOnlyList<MemberId>[] results = await Task.WhenAll(first, second).ConfigureAwait(true);

        Assert.Equal(7, results[0].Count + results[1].Count);
        long rows = await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1", room.Value).ConfigureAwait(true);
        Assert.Equal(8L, rows);
        Assert.Equal(8, await _db.AdminScalarAsync<int>("SELECT member_count FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearRoomHistoryForMembers_UpdatesListedMembersOnly_AndNeverLowersTheCursor()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("rmb5", 4).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], [m[0], m[1], m[2], m[3]]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = 9 WHERE room_id = '{room.Value}' AND member_id = '{m[2].Value}'").ConfigureAwait(true);
        PostgresRoomPreferenceStore prefs = new(_db.Runtime);

        int updated = await prefs.ClearRoomHistoryForMembersAsync(organization, room, [m[1], m[2], MemberId.NewVersion7()], 4).ConfigureAwait(true);

        Assert.Equal(2, updated);
        Assert.Equal(4L, await this.Cleared(room, m[1]).ConfigureAwait(true));
        Assert.Equal(9L, await this.Cleared(room, m[2]).ConfigureAwait(true));
        Assert.Equal(0L, await this.Cleared(room, m[3]).ConfigureAwait(true));
        Assert.Equal(0, await prefs.ClearRoomHistoryForMembersAsync(organization, room, [], 4).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearRoomHistoryForMembers_OtherOrganizationsRoom_UpdatesNothing()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("rmb6a", 2).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> _) = await _db.SeedOrganizationAsync("rmb6b", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, a[0], [a[0], a[1]]).ConfigureAwait(true);
        PostgresRoomPreferenceStore prefs = new(_db.Runtime);

        int updated = await prefs.ClearRoomHistoryForMembersAsync(organizationB, room, [a[0], a[1]], 7).ConfigureAwait(true);

        Assert.Equal(0, updated);
        Assert.Equal(0L, await this.Cleared(room, a[0]).ConfigureAwait(true));
        Assert.Equal(0L, await this.Cleared(room, a[1]).ConfigureAwait(true));
    }

    private Task<long> Cleared(RoomId room, MemberId member)
        => _db.AdminScalarAsync<long>("SELECT cleared_before_seq FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, member.Value);
}
