// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Identity.Members;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms.Invitations;

/// <summary>
/// An invitation sent while another writer holds the room row is written only after that writer committed, or not at all.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RoomInvitationLockIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

    private readonly IChatRealtimeNotifier _notifier = Substitute.For<IChatRealtimeNotifier>();
    private SendPathHarness _db = null!;
    private RoomInvitationService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _service = new RoomInvitationService(
            new PostgresRoomInvitationStore(_db.Runtime),
            _db.Rooms,
            _db.RoomAccess,
            new PostgresMemberDirectory(_db.Runtime),
            Substitute.For<IConnectionGroupMembership>(),
            _notifier,
            _db.Time);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task InvitationSentWhileAJoinHoldsTheRoom_IsNotWritten()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        OpStatus status = await this.SendBehindAsync(
            s,
            () => _db.Rooms.AddRoomMembersAsync(s.Organization, s.Room, [s.Invitee], _db.Now)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>(
            "SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, s.Invitee.Value).ConfigureAwait(true));
        Assert.Equal(0L, await this.InvitationRowsAsync(s).ConfigureAwait(true));
        Assert.Empty(_notifier.ReceivedCalls());
    }

    [Fact]
    public async Task InvitationSentWhileTheRoomIsBeingArchived_IsNotWritten()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        OpStatus status = await this.SendBehindAsync(
            s,
            () => _db.Moderation.DeleteRoomAsync(s.Organization, s.Room, default, _db.Now)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>(
            "SELECT count(*) FROM room WHERE id = $1 AND archived_at IS NOT NULL", s.Room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await this.InvitationRowsAsync(s).ConfigureAwait(true));
        Assert.Empty(_notifier.ReceivedCalls());
    }

    // Holds the room row on a connection of its own, queues the writer behind it and the invitation behind the writer, then lets
    // go: the row lock queue is first come, first served, so the writer commits while the invitation is on its way.
    private async Task<OpStatus> SendBehindAsync(Scenario s, Func<Task> writer)
    {
        Task write;
        Task<OpStatus> send;
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                using (NpgsqlCommand hold = new($"SELECT 1 FROM room WHERE id = '{s.Room.Value}' FOR UPDATE", holder, tx))
                {
                    _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                write = writer();
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(false);
                send = _service.SendRoomInvitationAsync(s.Context, s.Room, s.Invitee);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(false);

                await tx.CommitAsync().ConfigureAwait(false);
            }
        }

        await Task.WhenAll(write, send).WaitAsync(s_bound).ConfigureAwait(false);
        return await send.ConfigureAwait(false);
    }

    private async Task<Scenario> SeedAsync()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("lck", 2).ConfigureAwait(false);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], [members[0]]).ConfigureAwait(false);
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(SystemRoleCatalog.CreateSystemRoles(organization, _db.Now));
        RequestContext context = new() { OrganizationId = organization, MemberId = members[0], Permissions = permissions };
        return new Scenario(organization, room, members[1], context);
    }

    private Task<long> InvitationRowsAsync(Scenario s)
        => _db.AdminScalarAsync<long>("SELECT count(*) FROM room_invitation WHERE room_id = $1 AND invitee_id = $2", s.Room.Value, s.Invitee.Value);

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource cts = new(s_bound);
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(false) < count)
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private sealed record Scenario(OrganizationId Organization, RoomId Room, MemberId Invitee, RequestContext Context);
}
