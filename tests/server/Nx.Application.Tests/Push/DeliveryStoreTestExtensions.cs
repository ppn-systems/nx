// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Push;

namespace Nx.Application.Tests.Push;

/// <summary>One half at a time of the delivery stores' joined claim, for tests that are about only that half.</summary>
internal static class DeliveryStoreTestExtensions
{
    private static readonly TimeSpan s_never = TimeSpan.FromDays(36500);

    public static Task<IReadOnlyList<OutboundJobRecord>> ClaimOutboundJobsAsync(
        this IOutboundJobStore store, OrganizationId organizationId, Guid channelAccountId, int limit, CancellationToken ct = default)
        => store.ClaimOutboundJobsAsync(organizationId, channelAccountId, new OutboundTakeBack(s_never, s_never, 1), limit, ct);

    public static async Task<OutboundReclaimResult> ReclaimStaleOutboundJobsAsync(
        this IOutboundJobStore store,
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        int maxAttempts,
        CancellationToken ct = default)
    {
        OutboundReclaimResult result = default;
        OutboundTakeBack takeBack = new(claimLease, sendLease, maxAttempts) { TakenBack = taken => result = taken };
        _ = await store.ClaimOutboundJobsAsync(organizationId, channelAccountId, takeBack, 0, ct).ConfigureAwait(false);
        return result;
    }

    public static async Task<int> FailStaleOutboundJobsAsync(
        this IOutboundJobStore store,
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        string errorMessage,
        CancellationToken ct = default)
    {
        int failed = 0;
        OutboundTakeBack takeBack = new(claimLease, sendLease, 1) { InactiveReason = errorMessage, TakenBack = taken => failed = taken.Failed };
        _ = await store.ClaimOutboundJobsAsync(organizationId, channelAccountId, takeBack, 0, ct).ConfigureAwait(false);
        return failed;
    }

    public static async Task<IReadOnlyList<PushJob>> ClaimPushJobsAsync(
        this IPushDeliveryStore store, OrganizationId organizationId, int limit, CancellationToken ct = default)
        => (await store.ClaimPushJobsAsync(organizationId, s_never, s_never, limit, ct).ConfigureAwait(false)).Jobs;

    public static async Task<PushRecoveryResult> RecoverPushJobsAsync(
        this IPushDeliveryStore store, OrganizationId organizationId, TimeSpan staleClaimAge, TimeSpan maxJobAge, CancellationToken ct = default)
        => (await store.ClaimPushJobsAsync(organizationId, staleClaimAge, maxJobAge, 0, ct).ConfigureAwait(false)).Recovery;
}
