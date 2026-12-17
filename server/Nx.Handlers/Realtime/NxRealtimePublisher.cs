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

internal sealed class NxRealtimePublisher : IRealtimePublisher
{
    private readonly IConnectionHub _hub;
    private readonly IConnectionGroupRegistry _groups;
    private readonly NxConnectionRegistry _registry;

    public NxRealtimePublisher(
        IConnectionHub hub,
        IConnectionGroupRegistry groups,
        NxConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        _hub = hub;
        _groups = groups;
        _registry = registry;
    }

    public async Task JoinAuthenticatedGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        IConnection? connection = _hub.GetConnection(connectionKey);
        if (connection is null || connection.IsDisposed)
        {
            return;
        }

        await _groups.MapToUserAsync(memberId.Value.ToString("N"), connection, ct).ConfigureAwait(false);
        await _groups.AddToGroupAsync(FormatOrganizationGroup(organizationId), connection, ct).ConfigureAwait(false);
        await _groups.AddToGroupAsync(FormatMemberGroup(organizationId, memberId), connection, ct).ConfigureAwait(false);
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

    public Task DisconnectOrganizationAsync(
        OrganizationId organizationId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByOrganization(organizationId);
        return this.NotifyAndDisconnectAsync(connections, DeviceSessionId.Empty, reason, ct);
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
        SessionRevokeReasonWire wireReason = MapRevokeReason(reason);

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
                lease.Value.Reason = wireReason;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort notification before disconnect.
            }

            connection.Disconnect("session revoked");
        }
    }

    private static string FormatOrganizationGroup(OrganizationId organizationId)
        => string.Concat("o:", organizationId.Value.ToString("N"));

    private static string FormatMemberGroup(OrganizationId organizationId, MemberId memberId)
        => string.Concat("m:", organizationId.Value.ToString("N"), ":", memberId.Value.ToString("N"));

    private static SessionRevokeReasonWire MapRevokeReason(SessionRevokeReason reason)
        => reason switch
        {
            SessionRevokeReason.UserSignOut => SessionRevokeReasonWire.UserSignOut,
            SessionRevokeReason.AdminRevoked => SessionRevokeReasonWire.AdminRevoked,
            SessionRevokeReason.AccountDisabled => SessionRevokeReasonWire.AccountDisabled,
            SessionRevokeReason.OrganizationSuspended => SessionRevokeReasonWire.OrganizationSuspended,
            SessionRevokeReason.TokenReuseDetected => SessionRevokeReasonWire.TokenReuseDetected,
            SessionRevokeReason.RoleChanged => SessionRevokeReasonWire.RoleChanged,
            _ => SessionRevokeReasonWire.AdminRevoked,
        };
}
