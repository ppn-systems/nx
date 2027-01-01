// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class ConnectionGroupMembership : IConnectionGroupMembership
{
    private readonly IConnectionHub _hub;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly RoomGroupWatches _watches;

    public ConnectionGroupMembership(IConnectionHub hub, IConnectionGroupRegistry groups, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        _hub = hub;
        _groups = groups;
        _registry = registry;
        _watches = new RoomGroupWatches(this);
    }

    public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId)
        => _watches.Open(organizationId, memberId);

    public async Task JoinAuthenticatedGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        IConnection? connection = _hub.GetConnection(connectionKey);
        if (connection is null || connection.IsDisposed || this.IsHeld(connection))
        {
            return;
        }

        await _groups.MapToUserAsync(memberId.Value.ToString("N"), connection, ct).ConfigureAwait(false);
        await _groups.AddToGroupAsync(RealtimeGroupNames.Organization(organizationId), connection, ct).ConfigureAwait(false);
        await _groups.AddToGroupAsync(RealtimeGroupNames.Member(organizationId, memberId), connection, ct).ConfigureAwait(false);

        // A permission change that lands during these joins syncs the groups itself, and a join made from the older set could
        // then undo it: sync again until the set the groups follow is the current one.
        EffectivePermissionSet? synced = null;
        while (_registry.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
            && principal is not null
            && !ReferenceEquals(principal.Permissions, synced))
        {
            if (synced is null)
            {
                await this.JoinOmnichannelGroupsAsync(organizationId, connection, principal.Permissions, ct).ConfigureAwait(false);
            }
            else
            {
                await this.SyncOmnichannelGroupsAsync(organizationId, connection, principal.Permissions, ct).ConfigureAwait(false);
            }

            synced = principal.Permissions;
        }
    }

    public async Task JoinRoomGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        IReadOnlyList<RoomId> roomIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roomIds);

        IConnection? connection = _hub.GetConnection(connectionKey);
        if (connection is null || connection.IsDisposed || this.IsHeld(connection))
        {
            return;
        }

        for (int i = 0; i < roomIds.Count; i++)
        {
            if (connection.IsDisposed)
            {
                break;
            }

            await _groups.AddToGroupAsync(RealtimeGroupNames.Room(organizationId, roomIds[i]), connection, ct).ConfigureAwait(false);
        }
    }

    public async Task AddMemberToRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        string groupName = RealtimeGroupNames.Room(organizationId, roomId);

        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (!connection.IsDisposed)
            {
                await _groups.AddToGroupAsync(groupName, connection, ct).ConfigureAwait(false);
            }
        }
    }

    public Task RemoveMemberFromRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        // Recorded before the connections are listed, so a join that runs from here on finds it.
        _watches.RecordRemoval(organizationId, memberId, roomId);
        return this.LeaveRoomGroupAsync(organizationId, memberId, roomId);
    }

    // The removal has committed: a cancelled request must not leave the member in the group.
    internal async Task LeaveRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        string groupName = RealtimeGroupNames.Room(organizationId, roomId);

        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (!connection.IsDisposed)
            {
                await _groups.RemoveFromGroupAsync(groupName, connection, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // A connection that still has to change the password belongs to no group.
    private bool IsHeld(IConnection connection)
        => _registry.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
            && principal is { MustChangePassword: true };

    private async Task JoinOmnichannelGroupsAsync(
        OrganizationId organizationId,
        IConnection connection,
        EffectivePermissionSet permissions,
        CancellationToken ct)
    {
        if (!permissions.HasPermission(Permissions.OmnichannelConversationRead))
        {
            return;
        }

        await _groups.AddToGroupAsync(RealtimeGroupNames.Omnichannel(organizationId), connection, ct).ConfigureAwait(false);
        if (permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            await _groups.AddToGroupAsync(RealtimeGroupNames.OmnichannelManager(organizationId), connection, ct).ConfigureAwait(false);
        }

        if (permissions.HasPermission(Permissions.OmnichannelChannelAccountManage))
        {
            await _groups.AddToGroupAsync(RealtimeGroupNames.OmnichannelAccountManager(organizationId), connection, ct).ConfigureAwait(false);
        }
    }

    internal async Task SyncOmnichannelGroupsAsync(
        OrganizationId organizationId,
        IConnection connection,
        EffectivePermissionSet permissions,
        CancellationToken ct)
    {
        if (permissions.HasPermission(Permissions.OmnichannelConversationRead))
        {
            await _groups.AddToGroupAsync(RealtimeGroupNames.Omnichannel(organizationId), connection, ct).ConfigureAwait(false);
        }
        else
        {
            await _groups.RemoveFromGroupAsync(RealtimeGroupNames.Omnichannel(organizationId), connection, ct).ConfigureAwait(false);
        }

        if (permissions.HasPermission(Permissions.OmnichannelConversationRead)
            && permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            await _groups.AddToGroupAsync(RealtimeGroupNames.OmnichannelManager(organizationId), connection, ct).ConfigureAwait(false);
        }
        else
        {
            await _groups.RemoveFromGroupAsync(RealtimeGroupNames.OmnichannelManager(organizationId), connection, ct).ConfigureAwait(false);
        }

        if (permissions.HasPermission(Permissions.OmnichannelConversationRead)
            && permissions.HasPermission(Permissions.OmnichannelChannelAccountManage))
        {
            await _groups.AddToGroupAsync(RealtimeGroupNames.OmnichannelAccountManager(organizationId), connection, ct).ConfigureAwait(false);
        }
        else
        {
            await _groups.RemoveFromGroupAsync(RealtimeGroupNames.OmnichannelAccountManager(organizationId), connection, ct).ConfigureAwait(false);
        }
    }
}
