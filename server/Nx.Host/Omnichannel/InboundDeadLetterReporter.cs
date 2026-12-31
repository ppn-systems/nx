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

/// <summary>Reports the dead-lettered inbound backlog per organization: counted at most every five minutes, logged at most hourly.</summary>
internal sealed class InboundDeadLetterReporter(IInboundEventStore inboundEvents, TimeProvider time, ILogger logger)
{
    private static readonly TimeSpan s_checkInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_reportInterval = TimeSpan.FromHours(1);

    private readonly Dictionary<OrganizationId, DateTimeOffset> _lastChecked = [];
    private readonly Dictionary<OrganizationId, DateTimeOffset> _lastReported = [];

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing backlog count must not stop the sweep of other organizations.")]
    public async Task ReportIfDueAsync(OrganizationId organizationId, CancellationToken ct)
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
            int count = await inboundEvents.CountDeadLetteredInboundEventsAsync(organizationId, ct).ConfigureAwait(false);
            bool due;
            lock (_lastReported)
            {
                due = count > 0
                    && (!_lastReported.TryGetValue(organizationId, out DateTimeOffset last) || now - last >= s_reportInterval);
                if (due)
                {
                    _lastReported[organizationId] = now;
                }
            }

            if (due)
            {
                logger.InboundDeadLetterBacklog(organizationId.Value, count);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.SweepFailed(ex);
        }
    }
}
