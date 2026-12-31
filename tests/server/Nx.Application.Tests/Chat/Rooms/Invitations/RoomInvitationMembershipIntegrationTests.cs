// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.OrganizationUnits;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms.Invitations;

/// <summary>A membership write settles or cancels the member's pending invitation, so an old one never brings a removed member back.</summary>
[Trait("Category", "Integration")]
public sealed class RoomInvitationMembershipIntegrationTests : IAsyncLifetime
{
    private const short Pending = 1;
    private const short Accepted = 2;
    private const short Cancelled = 4;

    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

    private SendPathHarness _db = null!;
    private PostgresRoomInvitationStore _invitations = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _invitations = new PostgresRoomInvitationStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvitedThenAddedThenRemoved_AcceptFindsNothing_AndInsertsNoMember(bool left)
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        RoomInvitationId invitation = await this.InviteAsync(s, s.Room, s.Invitee).ConfigureAwait(true);

        (IReadOnlyList<MemberId> added, IReadOnlyList<ClosedRoomInvitation> settled) =
            await _db.Rooms.AddRoomMembersAsync(s.Organization, s.Room, [s.Invitee], _db.Now).ConfigureAwait(true);

        Assert.Equal([s.Invitee], added);
        Assert.Equal([new ClosedRoomInvitation(s.Invitee, invitation)], settled);
        Assert.Equal(Accepted, await this.StatusAsync(invitation).ConfigureAwait(true));
        Assert.Empty(await _invitations.ListPendingRoomInvitationsAsync(s.Organization, s.Invitee).ConfigureAwait(true));

        (bool removed, RoomInvitationId cancelled) = await this.RemoveAsync(s, left).ConfigureAwait(true);

        Assert.True(removed);
        Assert.True(cancelled.IsEmpty);
        await this.AssertAcceptFindsNothingAsync(s, invitation).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvitationWrittenAfterTheJoin_IsCancelledByTheRemoval_AndOtherInvitationsAreUntouched(bool left)
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        Scenario other = await this.SeedAsync().ConfigureAwait(true);
        RoomId secondRoom = await _db.CreateChannelAsync(s.Organization, RoomKind.PrivateChannel, s.Owner, [s.Owner]).ConfigureAwait(true);
        _ = await _db.Rooms.AddRoomMembersAsync(s.Organization, s.Room, [s.Invitee], _db.Now).ConfigureAwait(true);
        RoomInvitationId invitation = await this.SeedInvitationOfMemberAsync(s, s.Room, s.Invitee).ConfigureAwait(true);
        RoomInvitationId otherMember = await this.InviteAsync(s, s.Room, s.Other).ConfigureAwait(true);
        RoomInvitationId otherRoom = await this.InviteAsync(s, secondRoom, s.Invitee).ConfigureAwait(true);
        RoomInvitationId otherOrganization = await this.InviteAsync(other, other.Room, other.Invitee).ConfigureAwait(true);

        (bool removed, RoomInvitationId cancelled) = await this.RemoveAsync(s, left).ConfigureAwait(true);

        Assert.True(removed);
        Assert.Equal(invitation, cancelled);
        Assert.Equal(Cancelled, await this.StatusAsync(invitation).ConfigureAwait(true));
        Assert.Equal(Pending, await this.StatusAsync(otherMember).ConfigureAwait(true));
        Assert.Equal(Pending, await this.StatusAsync(otherRoom).ConfigureAwait(true));
        Assert.Equal(Pending, await this.StatusAsync(otherOrganization).ConfigureAwait(true));
        await this.AssertAcceptFindsNothingAsync(s, invitation).ConfigureAwait(true);
    }

    [Fact]
    public async Task RemovingSomeoneWhoIsNotAMember_LeavesTheirInvitationPending()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        RoomInvitationId invitation = await this.InviteAsync(s, s.Room, s.Invitee).ConfigureAwait(true);

        (bool removed, RoomInvitationId cancelled) = await this.RemoveAsync(s, left: false).ConfigureAwait(true);

        Assert.False(removed);
        Assert.True(cancelled.IsEmpty);
        Assert.Equal(Pending, await this.StatusAsync(invitation).ConfigureAwait(true));
    }

    [Fact]
    public async Task InvitationSentAfterTheRemoval_CanBeAccepted()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        _ = await _db.Rooms.AddRoomMembersAsync(s.Organization, s.Room, [s.Invitee], _db.Now).ConfigureAwait(true);
        _ = await this.SeedInvitationOfMemberAsync(s, s.Room, s.Invitee).ConfigureAwait(true);
        _ = await this.RemoveAsync(s, left: false).ConfigureAwait(true);

        RoomInvitationId later = await this.InviteAsync(s, s.Room, s.Invitee).ConfigureAwait(true);
        RoomInvitationAcceptResult result = await _invitations.AcceptRoomInvitationAsync(s.Organization, later, s.Invitee, _db.Now).ConfigureAwait(true);

        Assert.Equal(RoomInvitationAcceptStatus.Accepted, result.Status);
        Assert.Equal(1L, await this.MembershipRowsAsync(s.Room, s.Invitee).ConfigureAwait(true));
    }

    [Fact]
    public async Task JoiningThePublicChannel_SettlesTheInvitation()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        RoomId channel = await _db.CreateChannelAsync(s.Organization, RoomKind.PublicChannel, s.Owner, [s.Owner]).ConfigureAwait(true);
        RoomInvitationId invitation = await this.InviteAsync(s, channel, s.Invitee).ConfigureAwait(true);
        RoomInvitationId otherMember = await this.InviteAsync(s, channel, s.Other).ConfigureAwait(true);

        (bool joined, RoomInvitationId settled) = await _db.Rooms.JoinPublicChannelAsync(s.Organization, channel, s.Invitee, _db.Now).ConfigureAwait(true);

        Assert.True(joined);
        Assert.Equal(invitation, settled);
        Assert.Equal(Accepted, await this.StatusAsync(invitation).ConfigureAwait(true));
        Assert.Equal(Pending, await this.StatusAsync(otherMember).ConfigureAwait(true));
    }

    [Fact]
    public async Task UnitReconciliation_SettlesOnAdd_AndCancelsOnRemove()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        PostgresOrganizationUnitStore units = new(_db.Runtime);
        OrganizationUnitMutationOutcome unit = await units.CreateUnitAsync(s.Organization, s.Owner, OrganizationUnitKind.Class, "A1", _db.Now).ConfigureAwait(true);
        RoomInvitationId invitation = await this.InviteAsync(s, unit.RoomId, s.Invitee).ConfigureAwait(true);
        RoomInvitationId unassigned = await this.InviteAsync(s, unit.RoomId, s.Other).ConfigureAwait(true);

        OrganizationUnitMutationOutcome added = await units.ChangeUnitMembersAsync(s.Organization, s.Owner, unit.UnitId, [s.Invitee], [], _db.Now).ConfigureAwait(true);

        Assert.Equal([new ClosedRoomInvitation(s.Invitee, invitation)], added.ClosedInvitations);
        Assert.Equal(Accepted, await this.StatusAsync(invitation).ConfigureAwait(true));
        Assert.Equal(Pending, await this.StatusAsync(unassigned).ConfigureAwait(true));

        RoomInvitationId late = await this.SeedInvitationOfMemberAsync(s, unit.RoomId, s.Invitee).ConfigureAwait(true);
        OrganizationUnitMutationOutcome removed = await units.ChangeUnitMembersAsync(s.Organization, s.Owner, unit.UnitId, [], [s.Invitee], _db.Now).ConfigureAwait(true);

        Assert.Equal([s.Invitee], removed.RoomRemovedMemberIds);
        Assert.Equal([new ClosedRoomInvitation(s.Invitee, late)], removed.ClosedInvitations);
        Assert.Equal(Cancelled, await this.StatusAsync(late).ConfigureAwait(true));
        Assert.Equal(Pending, await this.StatusAsync(unassigned).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcceptAndRemoveAtTheSameTime_EndInAValidOrder(bool acceptFirst)
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        _ = await _db.Rooms.AddRoomMembersAsync(s.Organization, s.Room, [s.Invitee], _db.Now).ConfigureAwait(true);
        RoomInvitationId invitation = await this.SeedInvitationOfMemberAsync(s, s.Room, s.Invitee).ConfigureAwait(true);

        Task<RoomInvitationAcceptResult>? accept = null;
        Task<(bool Removed, RoomInvitationId CancelledInvitationId)>? remove = null;
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new($"SELECT 1 FROM room WHERE id = '{s.Room.Value}' FOR UPDATE", holder, tx))
                {
                    _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                // The row lock queue is first come, first served: the writer started first also commits first.
                for (int i = 0; i < 2; i++)
                {
                    if (i == 0 == acceptFirst)
                    {
                        accept = _invitations.AcceptRoomInvitationAsync(s.Organization, invitation, s.Invitee, _db.Now);
                    }
                    else
                    {
                        remove = this.RemoveAsync(s, left: false);
                    }

                    await this.WaitForLockWaitersAsync(i + 1).ConfigureAwait(true);
                }

                await tx.CommitAsync().ConfigureAwait(true);
                await Task.WhenAll(accept!, remove!).WaitAsync(s_bound).ConfigureAwait(true);
            }
        }

        RoomInvitationAcceptResult accepted = await accept!.ConfigureAwait(true);
        (bool removed, RoomInvitationId _) = await remove!.ConfigureAwait(true);
        Assert.True(removed);
        Assert.Equal(acceptFirst ? RoomInvitationAcceptStatus.Accepted : RoomInvitationAcceptStatus.NotFound, accepted.Status);
        Assert.Equal(acceptFirst ? Accepted : Cancelled, await this.StatusAsync(invitation).ConfigureAwait(true));
        Assert.Equal(0L, await this.MembershipRowsAsync(s.Room, s.Invitee).ConfigureAwait(true));
        Assert.Equal(1, await _db.AdminScalarAsync<int>("SELECT member_count FROM room WHERE id = $1", s.Room.Value).ConfigureAwait(true));
    }

    private async Task<Scenario> SeedAsync()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("inv" + Guid.NewGuid().ToString("N")[..8], 3).ConfigureAwait(false);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], [members[0]]).ConfigureAwait(false);
        return new Scenario(organization, room, members[0], members[1], members[2]);
    }

    private async Task<RoomInvitationId> InviteAsync(Scenario s, RoomId room, MemberId invitee)
    {
        (RoomInvitationCreateStatus status, RoomInvitationId id) = await _invitations
            .CreateRoomInvitationAsync(s.Organization, RoomInvitationId.NewVersion7(), room, s.Owner, invitee, _db.Now)
            .ConfigureAwait(false);
        Assert.Equal(RoomInvitationCreateStatus.Created, status);
        return id;
    }

    // A pending invitation of somebody who is already a member, which the store no longer writes but rows written before can
    // still hold.
    private async Task<RoomInvitationId> SeedInvitationOfMemberAsync(Scenario s, RoomId room, MemberId invitee)
    {
        RoomInvitationId id = RoomInvitationId.NewVersion7();
        await _db.ExecAdminAsync(
            "INSERT INTO room_invitation (organization_id, id, room_id, inviter_id, invitee_id, status, created_at, updated_at) "
            + $"VALUES ('{s.Organization.Value}', '{id.Value}', '{room.Value}', '{s.Owner.Value}', '{invitee.Value}', {Pending}, now(), now())").ConfigureAwait(false);
        return id;
    }

    private Task<(bool Removed, RoomInvitationId CancelledInvitationId)> RemoveAsync(Scenario s, bool left)
        => left
            ? _db.Rooms.LeaveRoomAsync(s.Organization, s.Room, s.Invitee)
            : _db.Moderation.RemoveRoomMemberAsync(s.Organization, s.Room, s.Invitee);

    private async Task AssertAcceptFindsNothingAsync(Scenario s, RoomInvitationId invitation)
    {
        RoomInvitationAcceptResult result = await _invitations.AcceptRoomInvitationAsync(s.Organization, invitation, s.Invitee, _db.Now).ConfigureAwait(false);
        Assert.Equal(RoomInvitationAcceptStatus.NotFound, result.Status);
        Assert.Equal(0L, await this.MembershipRowsAsync(s.Room, s.Invitee).ConfigureAwait(false));
    }

    private Task<long> MembershipRowsAsync(RoomId room, MemberId member)
        => _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, member.Value);

    private Task<short> StatusAsync(RoomInvitationId id)
        => _db.AdminScalarAsync<short>("SELECT status FROM room_invitation WHERE id = $1", id.Value);

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource cts = new(s_bound);
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(false) < count)
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private sealed record Scenario(OrganizationId Organization, RoomId Room, MemberId Owner, MemberId Invitee, MemberId Other);
}
