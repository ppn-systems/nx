// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Persistence.Omnichannel.Routing;

namespace Nx.Host.Composition;

/// <summary>Bundle of the segregated routing persistence ports backed by one PostgreSQL data source.</summary>
internal sealed record RoutingStores
{
    /// <summary>Gets the routing settings, agent pool and cycle store.</summary>
    public required IRoutingSettingsStore Settings { get; init; }

    /// <summary>Gets the agent availability and workload store.</summary>
    public required IAgentAvailabilityStore Availability { get; init; }

    /// <summary>Gets the transactional auto-assignment store.</summary>
    public required IAutoAssignStore AutoAssign { get; init; }

    /// <summary>Gets the routing work-discovery store.</summary>
    public required IRoutingQueueStore Queue { get; init; }
}
