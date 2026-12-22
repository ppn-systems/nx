// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>Pure load-balanced pick of automatic assignment: the unreplied cap, then the least loaded agent. Performs no I/O.</summary>
public static class AutoAssignPicker
{
    /// <summary>
    /// Picks the candidate under the cap with the fewest unreplied conversations. Equal loads go to the agent assigned longest ago,
    /// an agent never assigned first; a full tie keeps the candidate order.
    /// </summary>
    /// <param name="candidates">Eligible members in preference order.</param>
    /// <param name="loads">Per-agent workload rows; a member without a row has no unreplied conversation.</param>
    /// <param name="pool">Routing pool carrying each agent's last assignment time; a member outside it counts as never assigned.</param>
    /// <param name="maxUnrepliedPerAgent">Cap; <c>0</c> or less means unlimited.</param>
    /// <returns>The member id, or <see langword="null"/> when no candidate is under the cap.</returns>
    public static Guid? PickLeastLoaded(
        List<Guid> candidates,
        IReadOnlyList<AgentLoad> loads,
        IReadOnlyList<RoutingAgent> pool,
        int maxUnrepliedPerAgent)
    {
        ArgumentNullException.ThrowIfNull(pool);
        List<Guid> eligible = RoutingEligibility.FilterUnderUnrepliedCap(candidates, loads, maxUnrepliedPerAgent);

        Dictionary<Guid, int> unreplied = [];
        for (int i = 0; i < loads.Count; i++)
        {
            unreplied[loads[i].MemberId] = loads[i].Unreplied;
        }

        Dictionary<Guid, DateTimeOffset?> lastAssigned = [];
        for (int i = 0; i < pool.Count; i++)
        {
            lastAssigned[pool[i].MemberId] = pool[i].LastAssignedAt;
        }

        Guid? best = null;
        int bestLoad = 0;
        DateTimeOffset bestLast = default;
        for (int i = 0; i < eligible.Count; i++)
        {
            int load = unreplied.GetValueOrDefault(eligible[i]);
            DateTimeOffset last = lastAssigned.GetValueOrDefault(eligible[i]) ?? DateTimeOffset.MinValue;
            if (best is null || load < bestLoad || (load == bestLoad && last < bestLast))
            {
                best = eligible[i];
                bestLoad = load;
                bestLast = last;
            }
        }

        return best;
    }
}
