// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class SessionRealtimeControl : ISessionRealtimeControl
{
    private readonly ConnectionRegistry _registry;
    private readonly ConnectionGroupMembership _membership;
    private readonly RealtimeFailureLog _failures;

    public SessionRealtimeControl(ConnectionRegistry registry, ConnectionGroupMembership membership, RealtimeFailureLog? failures = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(membership);
        _registry = registry;
        _membership = membership;
        _failures = failures ?? RealtimeFailureLog.Disabled;
    }

    public Task DisconnectDeviceSessionAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        // Recorded before the lookup: a connection that is not bound yet reads this when it binds.
        _registry.RecordRevocation(organizationId, memberId, sessionId, reason);
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByDeviceSession(organizationId, memberId, sessionId);
        return this.NotifyAndDisconnectAsync(organizationId, connections, sessionId, reason, ct);
    }

    public Task DisconnectMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        _registry.RecordRevocation(organizationId, memberId, DeviceSessionId.Empty, reason);
        IReadOnlyList<IConnection> connections = _registry.FindAllConnectionsByMember(organizationId, memberId);
        return this.NotifyAndDisconnectAsync(organizationId, connections, DeviceSessionId.Empty, reason, ct);
    }

    /// <summary>
    /// Ends the password gate of the member's connections and gives them the groups and rooms a sign-in gives. The change
    /// has committed, so no cancellation of its request stops this.
    /// </summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The password is changed; a connection that misses a group joins its rooms at its next sync.")]
    public async Task ReleasePasswordGateAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IConnectionRoomBinder? roomBinder)
    {
        IReadOnlyList<IConnection> connections = _registry.ReleasePasswordGate(organizationId, memberId);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            try
            {
                await _membership
                    .JoinAuthenticatedGroupsAsync(connection.ConnectionId, organizationId, memberId, CancellationToken.None)
                    .ConfigureAwait(false);
                if (roomBinder is not null && _registry.TryBuildRequestContext(connection, CancellationToken.None, out RequestContext context))
                {
                    await roomBinder.BindConnectionRoomsAsync(context, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.PasswordGateReleased, organizationId, ex);
            }

            // A change of roles while the connection was held sent it nothing.
            await this.PushPermissionsAsync(organizationId, memberId, connection, CancellationToken.None).ConfigureAwait(false);
        }
    }

    public async Task NotifyMemberPermissionsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        if (!_registry.UpdateMemberPermissions(organizationId, memberId, permissions, permissionEpoch))
        {
            return;
        }

        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        for (int i = 0; i < connections.Count; i++)
        {
            await this.PushPermissionsAsync(organizationId, memberId, connections[i], ct).ConfigureAwait(false);
        }
    }

    // Sends what the connection holds now, not what this call was given, and sends again when a newer set was applied while a
    // send was on its way: whichever of two overlapping notifications finishes last leaves the groups and the client with the
    // newer state, without a lock held over a send. A further pass repairs what another caller sent, so this caller's
    // cancellation does not stop it; the send timeout still bounds it.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort live permission push; connection principal and level are already updated.")]
    private async Task PushPermissionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IConnection connection,
        CancellationToken ct)
    {
        EffectivePermissionSet? sent = null;
        while (!connection.IsDisposed
            && _registry.TryGetAppliedPermissions(connection.ConnectionId, organizationId, memberId, out EffectivePermissionSet? current, out int epoch)
            && !ReferenceEquals(current, sent))
        {
            try
            {
                await _membership.SyncOmnichannelGroupsAsync(organizationId, connection, current, ct).ConfigureAwait(false);

                using PacketScope<MemberPermissionsChangedEvent> lease = PacketFactory<MemberPermissionsChangedEvent>.Acquire();
                lease.Value.RoleSlugs = [.. current.RoleSlugs];
                lease.Value.EffectivePermissions = [.. current.FlattenedPermissions];
                lease.Value.PermissionEpoch = epoch;
                lease.Value.IsOrganizationAdmin = current.IsOrganizationAdminOrOwner;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.MemberPermissionsChanged, organizationId, ex);
            }

            sent = current;
            ct = CancellationToken.None;
        }
    }

    // Side by side: one device that does not read holds up no other. Every principal is cleared before the first wait.
    private Task NotifyAndDisconnectAsync(
        OrganizationId organizationId,
        IReadOnlyList<IConnection> connections,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct)
    {
        List<Task> closing = new(connections.Count);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            _registry.ClearPrincipal(connection.ConnectionId);
            closing.Add(this.NotifyAndCloseAsync(organizationId, connection, sessionId, reason, ct));
        }

        return Task.WhenAll(closing);
    }

    // The connection is closed whatever became of the notice: a cancelled write may have left a part of it on the wire.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push notification before forcing connection disconnect.")]
    private async Task NotifyAndCloseAsync(
        OrganizationId organizationId,
        IConnection connection,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct)
    {
        try
        {
            await SessionRevokedNotice.SendAsync(connection, sessionId, reason, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.SessionRevoked, organizationId, ex);
        }

        connection.Disconnect(SessionRevokedNotice.CloseReason);
    }
}
