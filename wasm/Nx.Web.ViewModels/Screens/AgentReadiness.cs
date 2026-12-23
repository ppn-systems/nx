// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Omnichannel;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Why an agent cannot be given a new customer now.</summary>
public enum AgentBlocker
{
    /// <summary>Nothing known stands in the way.</summary>
    None,

    /// <summary>The agent paused receiving.</summary>
    Away,

    /// <summary>The agent is locked.</summary>
    Locked,

    /// <summary>The account is no longer active in the organization.</summary>
    Inactive,

    /// <summary>Every list the agent is on shares new conversations among online agents only, and the agent is offline.</summary>
    Offline,

    /// <summary>The agent holds as many unanswered conversations as every list allows.</summary>
    Full,
}

/// <summary>
/// What the portal can tell about an agent from the packets it has: the receive state, the account, and the online rule
/// and unanswered limit of the lists that share conversations by themselves. Working hours are not considered.
/// </summary>
public static class AgentReadiness
{
    /// <summary>Returns why the agent cannot be given a new customer, or <see cref="AgentBlocker.None"/>.</summary>
    /// <param name="agent">The agent as the server reports it.</param>
    /// <param name="isActive">Whether the account is active; true when unknown.</param>
    /// <param name="lists">The settings of the lists the agent is on; empty when none or unknown.</param>
    public static AgentBlocker Of(AgentAvailabilitySnapshot agent, bool isActive, IEnumerable<RoutingSettingsSnapshot> lists)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(lists);
        if (!isActive)
        {
            return AgentBlocker.Inactive;
        }

        if (agent.Availability == AgentAvailability.Locked)
        {
            return AgentBlocker.Locked;
        }

        if (agent.Availability == AgentAvailability.Away)
        {
            return AgentBlocker.Away;
        }

        AgentBlocker first = AgentBlocker.None;
        // Only a list that shares by itself can block; a manual list never makes up for one that does.
        foreach (RoutingSettingsSnapshot list in lists.Where(SharesByItself))
        {
            AgentBlocker here = In(agent, list);
            if (here == AgentBlocker.None)
            {
                return AgentBlocker.None;
            }

            first = first == AgentBlocker.None ? here : first;
        }

        return first;
    }

    /// <summary>Returns whether the server assigns new conversations of this list without anybody acting.</summary>
    public static bool SharesByItself(RoutingSettingsSnapshot list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.Mode is RoutingMode.RoundRobin or RoutingMode.LoadBalanced;
    }

    private static AgentBlocker In(AgentAvailabilitySnapshot agent, RoutingSettingsSnapshot list)
    {
        if (list.OnlinePolicy == OnlinePolicy.OnlineOnly && !agent.IsOnline)
        {
            return AgentBlocker.Offline;
        }

        return list.MaxUnrepliedPerAgent > 0 && agent.Unreplied >= list.MaxUnrepliedPerAgent
            ? AgentBlocker.Full
            : AgentBlocker.None;
    }
}
