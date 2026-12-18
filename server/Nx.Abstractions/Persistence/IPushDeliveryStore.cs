// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Persistence port for the push delivery satellite: claims <c>notification_outbox</c> rows, reads active
/// devices, and records delivery outcomes. Every method is scoped to one organization except
/// <see cref="ListOrganizationIdsAsync"/>.
/// </summary>
public interface IPushDeliveryStore
{
    /// <summary>Lists all organization ids (ids only) so a sweep can claim per organization.</summary>
    Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default);

    /// <summary>
    /// Claims up to <paramref name="limit"/> due pending rows (<c>FOR UPDATE SKIP LOCKED</c>), moves them to
    /// <see cref="PushDeliveryState.Sending"/>, increments attempts, and returns each with its active devices.
    /// </summary>
    Task<IReadOnlyList<PushJob>> ClaimPushJobsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default);

    /// <summary>Lists non-invalidated devices of <paramref name="memberId"/>.</summary>
    Task<IReadOnlyList<PushDeviceRecord>> ListActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Marks a claimed job as sent.</summary>
    Task MarkPushJobSentAsync(OrganizationId organizationId, Guid outboxId, CancellationToken ct = default);

    /// <summary>Marks a claimed job as having no deliverable device.</summary>
    Task MarkPushJobNoDeviceAsync(OrganizationId organizationId, Guid outboxId, string failureCode, CancellationToken ct = default);

    /// <summary>Returns a claimed job to pending with a later due time.</summary>
    Task RetryPushJobAsync(OrganizationId organizationId, Guid outboxId, string failureCode, DateTimeOffset dueAt, CancellationToken ct = default);

    /// <summary>Marks a claimed job as permanently failed.</summary>
    Task FailPushJobAsync(OrganizationId organizationId, Guid outboxId, string failureCode, CancellationToken ct = default);

    /// <summary>Records a successful delivery to a device.</summary>
    Task MarkDeviceSuccessAsync(OrganizationId organizationId, Guid deviceId, CancellationToken ct = default);

    /// <summary>Invalidates a device whose token the provider reported as dead.</summary>
    Task InvalidateDeviceAsync(OrganizationId organizationId, Guid deviceId, CancellationToken ct = default);

    /// <summary>
    /// Inserts a device, or refreshes the existing row for the same <c>(provider, token)</c>. WNS channel URIs must
    /// pass <see cref="WnsChannelUri.IsValid"/>; otherwise an <see cref="ArgumentException"/> is thrown.
    /// </summary>
    Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default);

    /// <summary>
    /// Returns jobs stuck in <see cref="PushDeliveryState.Sending"/> longer than <paramref name="olderThan"/> to pending
    /// (worker crash recovery) and returns the number of rows touched.
    /// </summary>
    Task<int> ReleaseStaleClaimsAsync(OrganizationId organizationId, TimeSpan olderThan, CancellationToken ct = default);
}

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

    /// <summary>Invalidates (never deletes) every active device of <paramref name="memberId"/>.</summary>
    Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Invalidates one device only when it is owned by <paramref name="memberId"/>; returns whether a row changed.</summary>
    Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default);

    /// <summary>Keeps the newest <paramref name="maxActive"/> active devices (by <c>updated_at</c>) and invalidates the rest.</summary>
    Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default);
}
