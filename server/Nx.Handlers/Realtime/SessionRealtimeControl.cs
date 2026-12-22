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
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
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
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        return this.NotifyAndDisconnectAsync(organizationId, connections, DeviceSessionId.Empty, reason, ct);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort live permission push; connection principal and level are already updated.")]
    public async Task NotifyMemberPermissionsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        _registry.UpdateMemberPermissions(organizationId, memberId, permissions, permissionEpoch);
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        string[] roleSlugs = [.. permissions.RoleSlugs];
        string[] effectivePermissions = [.. permissions.FlattenedPermissions];
        bool isOrganizationAdmin = permissions.IsOrganizationAdminOrOwner;

        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            try
            {
                await _membership.SyncOmnichannelGroupsAsync(organizationId, connection, permissions, ct).ConfigureAwait(false);

                using PacketScope<MemberPermissionsChangedEvent> lease = PacketFactory<MemberPermissionsChangedEvent>.Acquire();
                lease.Value.RoleSlugs = roleSlugs;
                lease.Value.EffectivePermissions = effectivePermissions;
                lease.Value.PermissionEpoch = permissionEpoch;
                lease.Value.IsOrganizationAdmin = isOrganizationAdmin;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.MemberPermissionsChanged, organizationId, ex);
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push notification before forcing connection disconnect.")]
    private async Task NotifyAndDisconnectAsync(
        OrganizationId organizationId,
        IReadOnlyList<IConnection> connections,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct)
    {
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            _registry.ClearPrincipal(connection.ConnectionId);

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
}
