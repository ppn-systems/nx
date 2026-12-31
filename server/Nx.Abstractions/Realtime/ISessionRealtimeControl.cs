// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Segregated realtime port enforcing session disconnects and live RBAC permission updates.
/// </summary>
public interface ISessionRealtimeControl
{
    /// <summary>
    /// Notifies and disconnects live connections bound to <paramref name="sessionId"/>.
    /// </summary>
    Task DisconnectDeviceSessionAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct = default);

    /// <summary>
    /// Notifies and disconnects all live connections belonging to <paramref name="memberId"/>.
    /// </summary>
    Task DisconnectMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        CancellationToken ct = default);

    /// <summary>
    /// Updates live connections for <paramref name="memberId"/> with newly compiled RBAC permissions and pushes <c>MemberPermissionsChangedEvent</c>.
    /// </summary>
    Task NotifyMemberPermissionsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch,
        CancellationToken ct = default);
}
