// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nx.Handlers.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;
using Nx.Host.Configuration;

namespace Nx.Host.Composition;

/// <summary>Sizes the process-wide resume admission gate from the node's connection, pool and CPU limits.</summary>
internal static class ResumeGateComposition
{
    /// <summary>Replaces the untouched fallback gate with one sized for this node; a gate a test installed stays.</summary>
    /// <param name="options">The host options.</param>
    /// <param name="logger">The host logger.</param>
    internal static void SizeFromNode(HostOptions options, ILogger logger)
    {
        ResumeAdmissionGate current = IdentityHandlers.ResumeGate;
        if (current.Capacity == ResumeAdmissionGate.DefaultMaxConcurrent && current.QueueWait == ResumeAdmissionGate.DefaultQueueWait)
        {
            int poolMax = ResumeAdmissionSizing.ResolvePoolMax(options.PostgresConnectionString);
            int cpuCount = Environment.ProcessorCount;
            int slots = ResumeAdmissionSizing.Compute(options.MaxConnections, poolMax, cpuCount, options.ResumeMaxConcurrent);
            IdentityHandlers.ResumeGate = new ResumeAdmissionGate(slots, ResumeAdmissionGate.DefaultQueueWait, TimeProvider.System, logger);
            logger.ResumeGateSized(slots, (int)ResumeAdmissionGate.DefaultQueueWait.TotalMilliseconds, options.ResumeMaxConcurrent.HasValue ? "override" : "derived", poolMax, options.MaxConnections, cpuCount);
        }
    }
}
