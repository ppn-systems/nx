// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class SessionRealtimeControl : ISessionRealtimeControl
{
    private readonly ConnectionRegistry _registry;
    private readonly ConnectionGroupMembership _membership;

    public SessionRealtimeControl(ConnectionRegistry registry, ConnectionGroupMembership membership)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(membership);
        _registry = registry;
        _membership = membership;
    }

    public Task DisconnectDeviceSessionAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByDeviceSession(organizationId, memberId, sessionId);
        return this.NotifyAndDisconnectAsync(connections, sessionId, reason, ct);
    }

    public Task DisconnectMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        return this.NotifyAndDisconnectAsync(connections, DeviceSessionId.Empty, reason, ct);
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

        _registry.UpdateMemberPermissions(organizationId, memberId, permissions);
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        string[] roleSlugs = [.. permissions.RoleSlugs];
        string[] effectivePermissions = [.. permissions.FlattenedPermissions];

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

                using PacketScope<MemberPermissionsChanged> lease = PacketFactory<MemberPermissionsChanged>.Acquire();
                lease.Value.RoleSlugs = roleSlugs;
                lease.Value.EffectivePermissions = effectivePermissions;
                lease.Value.PermissionEpoch = permissionEpoch;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort permission push.
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push notification before forcing connection disconnect.")]
    private async Task NotifyAndDisconnectAsync(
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
                using PacketScope<SessionRevoked> lease = PacketFactory<SessionRevoked>.Acquire();
                lease.Value.DeviceSessionId = sessionId.Value;
                lease.Value.Reason = reason;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort notification before disconnect.
            }

            connection.Disconnect("session revoked");
        }
    }
}
