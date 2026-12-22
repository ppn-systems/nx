// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class RoomInvitationAcceptIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Accept_Success_InsertsMemberWithJoinedSeq_IncrementsCount_AndReturnsLockTimeValues()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET last_seq = 5 WHERE id = '{s.Room.Value}'").ConfigureAwait(true);
        int countBefore = await this.MemberCountAsync(s.Room).ConfigureAwait(true);
        bool allowHistory = await _db.AdminScalarAsync<bool>("SELECT allow_new_member_history FROM room WHERE id = $1", s.Room.Value).ConfigureAwait(true);

        RoomInvitationAcceptResult result = await s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now).ConfigureAwait(true);

        Assert.Equal(RoomInvitationAcceptStatus.Accepted, result.Status);
        Assert.True(result.MemberAdded);
        Assert.Equal(5L, result.RoomLastSeq);
        Assert.Equal(s.Inviter, result.InviterId);
        Assert.Equal(s.Room, result.RoomId);
        Assert.Equal(allowHistory, result.AllowNewMemberHistory);
        Assert.Equal(5L, await _db.AdminScalarAsync<long>("SELECT joined_seq FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, s.Invitee.Value).ConfigureAwait(true));
        Assert.Equal((short)RoomMemberRole.Member, await _db.AdminScalarAsync<short>("SELECT role FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, s.Invitee.Value).ConfigureAwait(true));
        Assert.Equal(countBefore + 1, await this.MemberCountAsync(s.Room).ConfigureAwait(true));
        Assert.Equal((short)2, await this.InvitationStatusAsync(s.InvitationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_RoomArchivedWhileWaitingForRoomLock_ReturnsRoomUnavailable_InvitationStaysPending_NoMemberRow()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        int countBefore = await this.MemberCountAsync(s.Room).ConfigureAwait(true);

        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await ExecAsync(holder, tx, $"UPDATE room SET archived_at = now(), meta_ver = meta_ver + 1 WHERE id = '{s.Room.Value}'").ConfigureAwait(true);

                Task<RoomInvitationAcceptResult> accept = s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);

                RoomInvitationAcceptResult result = await accept.WaitAsync(s_bound).ConfigureAwait(true);
                Assert.Equal(RoomInvitationAcceptStatus.RoomUnavailable, result.Status);
            }
        }

        Assert.Equal((short)1, await this.InvitationStatusAsync(s.InvitationId).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, s.Invitee.Value).ConfigureAwait(true));
        Assert.Equal(countBefore, await this.MemberCountAsync(s.Room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_RoomAlreadyArchived_ReturnsRoomUnavailable_InvitationStaysPending()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET archived_at = now() WHERE id = '{s.Room.Value}'").ConfigureAwait(true);

        RoomInvitationAcceptResult result = await s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now).ConfigureAwait(true);

        Assert.Equal(RoomInvitationAcceptStatus.RoomUnavailable, result.Status);
        Assert.Equal((short)1, await this.InvitationStatusAsync(s.InvitationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_TwoConcurrentAcceptsOfTheSameInvitation_ExactlyOneAccepted()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        int countBefore = await this.MemberCountAsync(s.Room).ConfigureAwait(true);

        RoomInvitationAcceptResult[] results;
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await ExecAsync(holder, tx, $"SELECT 1 FROM room WHERE id = '{s.Room.Value}' FOR UPDATE").ConfigureAwait(true);

                Task<RoomInvitationAcceptResult> first = s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now);
                Task<RoomInvitationAcceptResult> second = s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);

                results = await Task.WhenAll(first, second).WaitAsync(s_bound).ConfigureAwait(true);
            }
        }

        Assert.Equal(1, CountStatus(results, RoomInvitationAcceptStatus.Accepted));
        Assert.Equal(1, CountStatus(results, RoomInvitationAcceptStatus.NotFound));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, s.Invitee.Value).ConfigureAwait(true));
        Assert.Equal(countBefore + 1, await this.MemberCountAsync(s.Room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_InviteeAlreadyMember_ReturnsAcceptedWithMemberAddedFalse_CountUnchanged()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level) " +
            $"VALUES ('{s.Organization.Value}', '{s.Room.Value}', '{s.Invitee.Value}', {(short)RoomMemberRole.Member}, now(), 0, 0, 0, 0)").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET member_count = member_count + 1 WHERE id = '{s.Room.Value}'").ConfigureAwait(true);
        int countBefore = await this.MemberCountAsync(s.Room).ConfigureAwait(true);

        RoomInvitationAcceptResult result = await s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now).ConfigureAwait(true);

        Assert.Equal(RoomInvitationAcceptStatus.Accepted, result.Status);
        Assert.False(result.MemberAdded);
        Assert.Equal(countBefore, await this.MemberCountAsync(s.Room).ConfigureAwait(true));
        Assert.Equal((short)2, await this.InvitationStatusAsync(s.InvitationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_AlreadyAcceptedOrRejectedInvitation_ReturnsNotFound()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        _ = await s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now).ConfigureAwait(true);
        Assert.Equal(RoomInvitationAcceptStatus.NotFound, (await s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now).ConfigureAwait(true)).Status);

        await _db.ExecAdminAsync($"UPDATE room_invitation SET status = 3 WHERE id = '{s.InvitationId.Value}'").ConfigureAwait(true);
        Assert.Equal(RoomInvitationAcceptStatus.NotFound, (await s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Accept_ByAnotherInvitee_ReturnsNotFound_InvitationStaysPending()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        RoomInvitationAcceptResult result = await s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Other, _db.Now).ConfigureAwait(true);

        Assert.Equal(RoomInvitationAcceptStatus.NotFound, result.Status);
        Assert.Equal((short)1, await this.InvitationStatusAsync(s.InvitationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_FromAnotherOrganization_ReturnsNotFound_AndTouchesNothing()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> membersB) = await _db.SeedOrganizationAsync("accb", 2).ConfigureAwait(true);
        int countBefore = await this.MemberCountAsync(s.Room).ConfigureAwait(true);

        RoomInvitationAcceptResult withOrganizationBInvitee = await s.Store.AcceptRoomInvitationAsync(organizationB, s.InvitationId, membersB[0], _db.Now).ConfigureAwait(true);
        RoomInvitationAcceptResult withOrganizationAInvitee = await s.Store.AcceptRoomInvitationAsync(organizationB, s.InvitationId, s.Invitee, _db.Now).ConfigureAwait(true);

        Assert.Equal(RoomInvitationAcceptStatus.NotFound, withOrganizationBInvitee.Status);
        Assert.Equal(RoomInvitationAcceptStatus.NotFound, withOrganizationAInvitee.Status);
        Assert.Equal((short)1, await this.InvitationStatusAsync(s.InvitationId).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, s.Invitee.Value).ConfigureAwait(true));
        Assert.Equal(countBefore, await this.MemberCountAsync(s.Room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_QueuedBehindRoomLock_CompletesTogetherWithAddRoomMembersAndLeave_NoDeadlock_MemberCountMatchesRows()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await ExecAsync(holder, tx, $"SELECT 1 FROM room WHERE id = '{s.Room.Value}' FOR UPDATE").ConfigureAwait(true);

                Task<RoomInvitationAcceptResult> accept = s.Store.AcceptRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, _db.Now);
                Task<IReadOnlyList<MemberId>> add = _db.Rooms.AddRoomMembersAsync(s.Organization, s.Room, [s.Other], _db.Now);
                Task<bool> leave = _db.Rooms.LeaveRoomAsync(s.Organization, s.Room, s.Inviter);
                await this.WaitForLockWaitersAsync(3).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);

                await Task.WhenAll(accept, add, leave).WaitAsync(s_bound).ConfigureAwait(true);
            }
        }

        long rows = await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1", s.Room.Value).ConfigureAwait(true);
        Assert.Equal(rows, await this.MemberCountAsync(s.Room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Decline_DoesNotWaitForTheRoomLock()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await ExecAsync(holder, tx, $"SELECT 1 FROM room WHERE id = '{s.Room.Value}' FOR UPDATE").ConfigureAwait(true);

                (bool updated, RoomId _, MemberId _) = await s.Store
                    .RespondRoomInvitationAsync(s.Organization, s.InvitationId, s.Invitee, accept: false, _db.Now)
                    .WaitAsync(s_bound).ConfigureAwait(true);

                Assert.True(updated);
                await tx.CommitAsync().ConfigureAwait(true);
            }
        }

        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, s.Invitee.Value).ConfigureAwait(true));
        Assert.Equal((short)3, await this.InvitationStatusAsync(s.InvitationId).ConfigureAwait(true));
    }

    private static int CountStatus(RoomInvitationAcceptResult[] results, RoomInvitationAcceptStatus status)
    {
        int count = 0;
        for (int i = 0; i < results.Length; i++)
        {
            if (results[i].Status == status)
            {
                count++;
            }
        }

        return count;
    }

    private static async Task ExecAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        using NpgsqlCommand cmd = new(sql, connection, transaction);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<Scenario> SeedAsync()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("acc", 4).ConfigureAwait(false);
        MemberId owner = members[0];
        MemberId inviter = members[1];
        MemberId invitee = members[2];
        MemberId other = members[3];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner, inviter]).ConfigureAwait(false);

        PostgresRoomInvitationStore store = new(_db.Runtime);
        RoomInvitationId invitationId = RoomInvitationId.NewVersion7();
        (bool created, RoomInvitationId _) = await store
            .CreateRoomInvitationAsync(organization, invitationId, room, inviter, invitee, _db.Now)
            .ConfigureAwait(false);
        Assert.True(created);
        return new Scenario(store, organization, room, inviter, invitee, other, invitationId);
    }

    private async Task<int> MemberCountAsync(RoomId room)
        => await _db.AdminScalarAsync<int>("SELECT member_count FROM room WHERE id = $1", room.Value).ConfigureAwait(false);

    private async Task<short> InvitationStatusAsync(RoomInvitationId id)
        => await _db.AdminScalarAsync<short>("SELECT status FROM room_invitation WHERE id = $1", id.Value).ConfigureAwait(false);

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource cts = new(s_bound);
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(false) < count)
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private sealed record Scenario(
        PostgresRoomInvitationStore Store,
        OrganizationId Organization,
        RoomId Room,
        MemberId Inviter,
        MemberId Invitee,
        MemberId Other,
        RoomInvitationId InvitationId);
}
