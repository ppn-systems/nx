// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;

namespace Nx.Abstractions.Persistence.Push;

/// <summary>
/// Persistence port used by the Host to register and invalidate client push devices. Every method is scoped to one
/// organization (<c>organization_id</c> is in every statement).
/// </summary>
public interface IPushDeviceRegistry
{
    /// <summary>
    /// Inserts a device, or moves the existing row for the same <c>(provider, token)</c> to the new owner and clears
    /// <c>invalidated_at</c>. WNS channel URIs must pass <see cref="WnsChannelUri.IsValid"/>.
    /// </summary>
    Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default);

    /// <summary>Invalidates (never deletes) active devices registered from <paramref name="deviceSessionId"/>.</summary>
    Task<int> InvalidateDevicesForSessionAsync(OrganizationId organizationId, Guid deviceSessionId, CancellationToken ct = default);

    /// <summary>
    /// Invalidates (never deletes) active devices registered from any of <paramref name="deviceSessionIds"/> in one statement;
    /// an empty collection is a no-op that returns 0 and opens no connection.
    /// </summary>
    Task<int> InvalidateDevicesForSessionsAsync(OrganizationId organizationId, IReadOnlyCollection<DeviceSessionId> deviceSessionIds, CancellationToken ct = default);

    /// <summary>Invalidates (never deletes) every active device of <paramref name="memberId"/>.</summary>
    Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Invalidates one device only when it is owned by <paramref name="memberId"/>; returns whether a row changed.</summary>
    Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default);

    /// <summary>Keeps the newest <paramref name="maxActive"/> active devices (by <c>updated_at</c>) and invalidates the rest.</summary>
    Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default);
}
