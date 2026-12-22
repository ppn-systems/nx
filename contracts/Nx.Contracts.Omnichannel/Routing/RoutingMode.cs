// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// How new conversations are distributed to agents.
/// </summary>
public enum RoutingMode : byte
{
    /// <summary>No automatic assignment.</summary>
    Manual = 1,
    /// <summary>Agents claim unassigned conversations themselves.</summary>
    SelfClaim = 2,
    /// <summary>Weighted round-robin distribution.</summary>
    RoundRobin = 3,
    /// <summary>Assign to the agent with the fewest open conversations.</summary>
    LoadBalanced = 4,
}
