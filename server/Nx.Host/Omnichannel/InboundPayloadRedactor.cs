// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Redacts the payload of processed inbound events to <c>{}</c> once <see cref="InboundPayloadRetention"/> has passed
/// (data minimisation: PSIDs, message text and attachment URLs must not outlive their purpose). Rows and
/// <c>provider_event_key</c> stay so webhook retries and backfills keep deduping. Checked at most every ten minutes per organization.
/// </summary>
internal sealed class InboundPayloadRedactor(IInboundEventStore inboundEvents, TimeProvider time, ILogger logger)
{
    /// <summary>How long a processed event keeps its payload.</summary>
    public static readonly TimeSpan InboundPayloadRetention = TimeSpan.FromHours(24);

    internal const int BatchSize = 500;
    internal const int MaxBatchesPerCall = 20;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromMinutes(10);

    private readonly Dictionary<OrganizationId, DateTimeOffset> _lastChecked = [];

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing redaction pass must not stop the sweep of other organizations.")]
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

        try
        {
            DateTimeOffset cutoff = now - InboundPayloadRetention;
            int total = 0;
            for (int batch = 0; batch < MaxBatchesPerCall; batch++)
            {
                int redacted = await inboundEvents.RedactProcessedInboundPayloadsAsync(organizationId, cutoff, BatchSize, ct).ConfigureAwait(false);
                total += redacted;
                if (redacted < BatchSize)
                {
                    break;
                }
            }

            if (total > 0)
            {
                logger.InboundPayloadsRedacted(organizationId.Value, total);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.SweepFailed(ex);
        }
    }
}
