// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Domain.Identifiers;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Redacts the payload of inbound events to <c>{}</c> once their time has passed (data minimisation: PSIDs, message text and
/// attachment URLs must not outlive their purpose): a processed event after <see cref="InboundPayloadRetention"/>, a
/// dead-lettered one after <see cref="DeadLetteredPayloadRetention"/> unless the organization is under legal hold. Rows and
/// <c>provider_event_key</c> stay so webhook retries and backfills keep deduping. Checked at most every ten minutes per organization.
/// </summary>
internal sealed class InboundPayloadRedactor(IInboundEventStore inboundEvents, TimeProvider time, ILogger logger)
{
    /// <summary>How long a processed event keeps its payload.</summary>
    public static readonly TimeSpan InboundPayloadRetention = TimeSpan.FromHours(24);

    /// <summary>
    /// How long a dead-lettered event keeps its payload for a person who looks into the failure. It is well inside the
    /// window of the customer media sweep, so a media object that only this payload named is still taken.
    /// </summary>
    public static readonly TimeSpan DeadLetteredPayloadRetention = TimeSpan.FromDays(14);

    internal const int BatchSize = 500;
    internal const int MaxBatchesPerCall = 20;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromMinutes(10);

    private readonly Dictionary<OrganizationId, DateTimeOffset> _lastChecked = [];

    public async Task RedactIfDueAsync(OrganizationId organizationId, CancellationToken ct)
    {
        DateTimeOffset now = time.GetUtcNow();
        lock (_lastChecked)
        {
            if (_lastChecked.TryGetValue(organizationId, out DateTimeOffset checkedAt) && now - checkedAt < s_checkInterval)
            {
                return;
            }

            _lastChecked[organizationId] = now;
        }

        int processed = await this.RedactInBatchesAsync(
            inboundEvents.RedactProcessedInboundPayloadsAsync, organizationId, now - InboundPayloadRetention, ct).ConfigureAwait(false);
        if (processed > 0)
        {
            logger.InboundPayloadsRedacted(organizationId.Value, processed);
        }

        int deadLettered = await this.RedactInBatchesAsync(
            inboundEvents.RedactDeadLetteredInboundPayloadsAsync, organizationId, now - DeadLetteredPayloadRetention, ct).ConfigureAwait(false);
        if (deadLettered > 0)
        {
            logger.DeadLetteredPayloadsRedacted(organizationId.Value, deadLettered);
        }
    }

    // Returns the rows redacted, those of the batches before a failure included.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing redaction must not stop the other one or the sweep of other organizations.")]
    private async Task<int> RedactInBatchesAsync(
        Func<OrganizationId, DateTimeOffset, int, CancellationToken, Task<int>> redact,
        OrganizationId organizationId,
        DateTimeOffset cutoff,
        CancellationToken ct)
    {
        int total = 0;
        try
        {
            for (int batch = 0; batch < MaxBatchesPerCall; batch++)
            {
                int redacted = await redact(organizationId, cutoff, BatchSize, ct).ConfigureAwait(false);
                total += redacted;
                if (redacted < BatchSize)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.SweepFailed(ex);
        }

        return total;
    }
}
