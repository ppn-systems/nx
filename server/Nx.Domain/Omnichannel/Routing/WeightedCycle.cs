// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>Pure helpers for the persisted weighted round-robin cycle.</summary>
public static class WeightedCycle
{
    /// <summary>
    /// Builds a fresh cycle: one slot unit per weight unit, ordered by <c>SortOrder</c> or shuffled with
    /// <paramref name="random"/> (not security sensitive) when <paramref name="shuffle"/> is set.
    /// </summary>
    public static IReadOnlyList<CycleSlot> Refill(IReadOnlyList<RoutingAgent> agents, bool shuffle, Random? random = null)
    {
        ArgumentNullException.ThrowIfNull(agents);

        RoutingAgent[] ordered = [.. agents];
        Array.Sort(ordered, static (a, b) =>
        {
            int byOrder = a.SortOrder.CompareTo(b.SortOrder);
            return byOrder != 0 ? byOrder : a.MemberId.CompareTo(b.MemberId);
        });

        if (shuffle)
        {
            (random ?? Random.Shared).Shuffle(ordered);
        }

        CycleSlot[] slots = new CycleSlot[ordered.Length];
        for (int i = 0; i < ordered.Length; i++)
        {
            slots[i] = new CycleSlot(ordered[i].MemberId, i, Math.Max(1, ordered[i].Weight));
        }

        return slots;
    }

    /// <summary>
    /// Picks the lowest-position slot with remaining units among <paramref name="eligible"/>; returns
    /// <see langword="null"/> when no eligible member has units left (the caller refills and retries).
    /// </summary>
    public static Guid? Pick(IReadOnlyList<CycleSlot> cycle, IReadOnlyCollection<Guid> eligible)
    {
        ArgumentNullException.ThrowIfNull(cycle);
        ArgumentNullException.ThrowIfNull(eligible);

        CycleSlot? best = null;
        for (int i = 0; i < cycle.Count; i++)
        {
            CycleSlot slot = cycle[i];
            if (slot.Remaining <= 0 || !Contains(eligible, slot.MemberId))
            {
                continue;
            }

            if (best is null || slot.Position < best.Value.Position)
            {
                best = slot;
            }
        }

        return best?.MemberId;
    }

    private static bool Contains(IReadOnlyCollection<Guid> eligible, Guid id)
    {
        foreach (Guid candidate in eligible)
        {
            if (candidate == id)
            {
                return true;
            }
        }

        return false;
    }
}
