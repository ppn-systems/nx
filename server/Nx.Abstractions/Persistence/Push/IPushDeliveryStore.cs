// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;

namespace Nx.Abstractions.Persistence.Push;

/// <summary>What one claim did: the rows it recovered first, and the jobs it claimed.</summary>
public sealed record PushClaim(PushRecoveryResult Recovery, IReadOnlyList<PushJob> Jobs);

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
    /// Recovers and claims in one tenant transaction and, when no job is due, one round trip: jobs stuck in
    /// <see cref="PushDeliveryState.Sending"/> longer than <paramref name="staleClaimAge"/> return to pending (or fail when the
    /// retry budget is used up); then pending rows due for longer than <paramref name="maxJobAge"/> fail with code "expired";
    /// then up to <paramref name="limit"/> due pending rows (<c>FOR UPDATE SKIP LOCKED</c>) move to
    /// <see cref="PushDeliveryState.Sending"/>, their attempts counted, each with its active devices: not invalidated, and
    /// registered from a session of that member that exists, is not revoked and has not expired.
    /// </summary>
    Task<PushClaim> ClaimPushJobsAsync(
        OrganizationId organizationId,
        TimeSpan staleClaimAge,
        TimeSpan maxJobAge,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Records all outcomes of one claimed batch in one tenant transaction; only rows still in
    /// <see cref="PushDeliveryState.Sending"/> change; an empty list is a no-op that opens no connection.
    /// </summary>
    Task RecordPushOutcomesAsync(OrganizationId organizationId, IReadOnlyList<PushJobOutcome> outcomes, CancellationToken ct = default);

    /// <summary>
    /// Inserts a device, or refreshes the existing row for the same <c>(provider, token)</c>. WNS channel URIs must
    /// pass <see cref="WnsChannelUri.IsValid"/>; otherwise an <see cref="ArgumentException"/> is thrown.
    /// </summary>
    Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default);
}
