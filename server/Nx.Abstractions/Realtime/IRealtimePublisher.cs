// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Transport-agnostic realtime fan-out and session disconnect seam implemented by <c>Nx.Handlers</c>.
/// </summary>
public interface IRealtimePublisher
{
    /// <summary>
    /// Joins an authenticated connection to its organization and member realtime groups.
    /// </summary>
    Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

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
    /// Notifies and disconnects all live connections belonging to <paramref name="organizationId"/>.
    /// </summary>
    Task DisconnectOrganizationAsync(
        OrganizationId organizationId,
        SessionRevokeReason reason,
        CancellationToken ct = default);
}
