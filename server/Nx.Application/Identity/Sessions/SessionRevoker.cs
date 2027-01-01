// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Application.Identity.Sessions;

/// <summary>
/// The one place that ends device sessions: revoke in the store, then invalidate push devices (when a registry is
/// present), then disconnect live connections, in that order.
/// </summary>
internal sealed class SessionRevoker
{
    private readonly IDeviceSessionStore _sessionStore;
    private readonly ISessionRealtimeControl _realtimeControl;
    private readonly IPushDeviceRegistry _pushDevices;

    public SessionRevoker(IDeviceSessionStore sessionStore, ISessionRealtimeControl realtimeControl, IPushDeviceRegistry pushDevices)
    {
        _sessionStore = sessionStore;
        _realtimeControl = realtimeControl;
        _pushDevices = pushDevices;
    }

    /// <summary>
    /// Ends one session of <paramref name="memberId"/> and returns whether the store revoked a row. With
    /// <paramref name="stopWhenNothingRevoked"/> an unrevoked row leaves push devices and live connections untouched.
    /// </summary>
    public async Task<bool> RevokeSessionAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        MemberId? requiredOwnerMemberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        bool stopWhenNothingRevoked,
        CancellationToken ct = default)
    {
        bool revoked = await _sessionStore
            .RevokeDeviceSessionAsync(organizationId, sessionId, requiredOwnerMemberId, reason, nowUtc, auditEntry, ct)
            .ConfigureAwait(false);

        if (!revoked && stopWhenNothingRevoked)
        {
            return false;
        }

        _ = await _pushDevices
            .InvalidateDevicesForSessionAsync(organizationId, sessionId.Value, ct)
            .ConfigureAwait(false);

        await _realtimeControl
            .DisconnectDeviceSessionAsync(organizationId, memberId, sessionId, reason, ct)
            .ConfigureAwait(false);

        return revoked;
    }

    /// <summary>
    /// Invalidates the push devices of sessions the store has already revoked, then disconnects their connections.
    /// </summary>
    public async Task DisconnectRevokedSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<DeviceSessionId> sessionIds,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        if (sessionIds.Count == 0)
        {
            return;
        }

        _ = await _pushDevices
            .InvalidateDevicesForSessionsAsync(organizationId, sessionIds, ct)
            .ConfigureAwait(false);

        for (int i = 0; i < sessionIds.Count; i++)
        {
            await _realtimeControl
                .DisconnectDeviceSessionAsync(organizationId, memberId, sessionIds[i], reason, ct)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Ends every session of <paramref name="memberId"/>, whatever the store reports as revoked.</summary>
    public async Task RevokeAllSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        _ = await _sessionStore
            .RevokeAllMemberSessionsAsync(organizationId, memberId, reason, nowUtc, auditEntry, ct)
            .ConfigureAwait(false);

        _ = await _pushDevices
            .InvalidateDevicesForMemberAsync(organizationId, memberId, ct)
            .ConfigureAwait(false);

        await _realtimeControl
            .DisconnectMemberAsync(organizationId, memberId, reason, ct)
            .ConfigureAwait(false);
    }
}
