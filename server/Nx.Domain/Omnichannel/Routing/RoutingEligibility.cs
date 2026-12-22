// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Routing;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>
/// Pure eligibility rules of automatic routing: pool ordering, availability and sticky classification, the unreplied cap,
/// the presence filter, the off-hours policy and the "every queued conversation fails identically" shortcut.
/// Performs no I/O; time and presence are supplied by the caller.
/// </summary>
public static class RoutingEligibility
{
    /// <summary>Resolves whether routing may run now and whether only online agents count.</summary>
    /// <param name="settings">Account routing settings.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="onlineOnly">Receives <see langword="true"/> when only online agents are eligible.</param>
    /// <returns><see langword="false"/> when the conversation must stay queued (off-hours with the queue policy).</returns>
    public static bool TryResolveOnlineOnly(RoutingSettings settings, DateTimeOffset now, out bool onlineOnly)
    {
        ArgumentNullException.ThrowIfNull(settings);
        onlineOnly = settings.OnlinePolicy == OnlinePolicy.OnlineOnly;
        if (settings.UseWorkingHours && !WorkingHoursCalculator.IsWithin(now, settings.UtcOffsetMinutes, settings.WorkingDays))
        {
            if (settings.OffHoursPolicy == OffHoursPolicy.Queue)
            {
                return false;
            }

            onlineOnly |= settings.OffHoursPolicy == OffHoursPolicy.OnlineOnly;
        }

        return true;
    }

    /// <summary>Returns a copy of the pool ordered by <see cref="RoutingAgent.SortOrder"/> then member id.</summary>
    /// <param name="pool">Routing pool (not modified).</param>
    /// <returns>The ordered copy.</returns>
    public static List<RoutingAgent> OrderPool(IReadOnlyList<RoutingAgent> pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        List<RoutingAgent> ordered = [.. pool];
        ordered.Sort(static (a, b) =>
        {
            int byOrder = a.SortOrder.CompareTo(b.SortOrder);
            return byOrder != 0 ? byOrder : a.MemberId.CompareTo(b.MemberId);
        });
        return ordered;
    }

    /// <summary>Returns whether the member status must be looked up for an agent with the given availability.</summary>
    /// <param name="status">Agent receive status.</param>
    /// <param name="keepReturningCustomerAgent">Whether returning customers stay with their agent.</param>
    /// <returns><see langword="true"/> when a lookup is needed.</returns>
    public static bool NeedsMemberStatusLookup(AgentAvailability status, bool keepReturningCustomerAgent)
        => status == AgentAvailability.Available || IsStickyEligible(status, keepReturningCustomerAgent);

    /// <summary>Returns whether an agent may receive a returning customer.</summary>
    /// <param name="status">Agent receive status.</param>
    /// <param name="keepReturningCustomerAgent">Whether returning customers stay with their agent.</param>
    /// <returns><see langword="true"/> when the agent is sticky-eligible.</returns>
    public static bool IsStickyEligible(AgentAvailability status, bool keepReturningCustomerAgent)
        => keepReturningCustomerAgent && status != AgentAvailability.Locked;

    /// <summary>Picks the first previous assignee that is sticky-eligible, in order.</summary>
    /// <param name="previousAssigneeMemberIds">Previous assignees, most relevant first.</param>
    /// <param name="stickyEligible">Sticky-eligible members.</param>
    /// <returns>The member id, or <see langword="null"/> when none is eligible.</returns>
    public static Guid? PickSticky(IReadOnlyList<Guid> previousAssigneeMemberIds, IReadOnlySet<Guid> stickyEligible)
    {
        ArgumentNullException.ThrowIfNull(previousAssigneeMemberIds);
        ArgumentNullException.ThrowIfNull(stickyEligible);
        for (int i = 0; i < previousAssigneeMemberIds.Count; i++)
        {
            if (stickyEligible.Contains(previousAssigneeMemberIds[i]))
            {
                return previousAssigneeMemberIds[i];
            }
        }

        return null;
    }

    /// <summary>Keeps the agents whose unreplied count is below the cap.</summary>
    /// <param name="available">Available agents.</param>
    /// <param name="loads">Per-agent workload rows; an agent without a row is under the cap.</param>
    /// <param name="maxUnrepliedPerAgent">Cap; <c>0</c> or less means unlimited.</param>
    /// <returns><paramref name="available"/> itself when unlimited, otherwise a filtered list.</returns>
    public static List<Guid> FilterUnderUnrepliedCap(List<Guid> available, IReadOnlyList<AgentLoad> loads, int maxUnrepliedPerAgent)
    {
        ArgumentNullException.ThrowIfNull(available);
        ArgumentNullException.ThrowIfNull(loads);
        if (maxUnrepliedPerAgent <= 0)
        {
            return available;
        }

        Dictionary<Guid, int> unreplied = [];
        for (int i = 0; i < loads.Count; i++)
        {
            unreplied[loads[i].MemberId] = loads[i].Unreplied;
        }

        List<Guid> underCap = [];
        for (int i = 0; i < available.Count; i++)
        {
            if (!unreplied.TryGetValue(available[i], out int count) || count < maxUnrepliedPerAgent)
            {
                underCap.Add(available[i]);
            }
        }

        return underCap;
    }

    /// <summary>Applies the presence policy to the agents under the cap.</summary>
    /// <param name="underCap">Agents under the unreplied cap.</param>
    /// <param name="isOnline">Presence probe.</param>
    /// <param name="onlineOnly">Whether only online agents are eligible.</param>
    /// <param name="policy">Account presence policy.</param>
    /// <returns>The eligible agents.</returns>
    public static List<Guid> ApplyPresence(List<Guid> underCap, Func<Guid, bool> isOnline, bool onlineOnly, OnlinePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(underCap);
        ArgumentNullException.ThrowIfNull(isOnline);
        if (onlineOnly || policy == OnlinePolicy.PreferOnline)
        {
            List<Guid> online = [];
            for (int i = 0; i < underCap.Count; i++)
            {
                if (isOnline(underCap[i]))
                {
                    online.Add(underCap[i]);
                }
            }

            if (onlineOnly || online.Count > 0)
            {
                return online;
            }
        }

        return underCap;
    }

    /// <summary>Returns whether any of the agents is online.</summary>
    /// <param name="ids">Agents to probe.</param>
    /// <param name="isOnline">Presence probe.</param>
    /// <returns><see langword="true"/> when at least one agent is online.</returns>
    public static bool AnyOnline(IReadOnlyList<Guid> ids, Func<Guid, bool> isOnline)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(isOnline);
        for (int i = 0; i < ids.Count; i++)
        {
            if (isOnline(ids[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> only when every queued conversation of the account fails identically right now: off-hours with the
    /// queue policy, or (no sticky agent is possible and (nobody is available, or only online agents count and none is online)).
    /// </summary>
    /// <param name="settings">Account routing settings.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="eligibleLoaded">Whether the invariant eligibility data is loaded.</param>
    /// <param name="available">Available agents.</param>
    /// <param name="stickyEligibleCount">Number of sticky-eligible agents.</param>
    /// <param name="isOnline">Presence probe.</param>
    /// <returns><see langword="true"/> when routing cannot succeed for any queued conversation.</returns>
    public static bool IsStalled(
        RoutingSettings settings,
        DateTimeOffset now,
        bool eligibleLoaded,
        IReadOnlyList<Guid> available,
        int stickyEligibleCount,
        Func<Guid, bool> isOnline)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(available);
        ArgumentNullException.ThrowIfNull(isOnline);
        if (!TryResolveOnlineOnly(settings, now, out bool onlineOnly))
        {
            return true;
        }

        if (!eligibleLoaded)
        {
            return false;
        }

        bool stickyPossible = settings.KeepReturningCustomerAgent && stickyEligibleCount > 0;
        return !stickyPossible && (available.Count == 0 || (onlineOnly && !AnyOnline(available, isOnline)));
    }
}
