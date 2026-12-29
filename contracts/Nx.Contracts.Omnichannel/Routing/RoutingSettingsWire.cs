// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// Routing and distribution settings of one channel account. A value of <c>0</c> means off / unlimited for numeric limits.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoutingSettingsWire
{
    /// <summary>Wire-level bound for <see cref="Agents"/>; must equal <c>RoutingSettingsRules.MaxAgents</c>.</summary>
    public const int MaxAgents = 200;

    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoutingSettingsWire Create() => new();

    /// <summary>Channel account identifier.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Distribution mode.</summary>
    [SerializeOrder(1)]
    public RoutingMode Mode { get; set; }

    /// <summary>Presence policy.</summary>
    [SerializeOrder(2)]
    public OnlinePolicy OnlinePolicy { get; set; }

    /// <summary>Conversation visibility.</summary>
    [SerializeOrder(3)]
    public VisibilityMode Visibility { get; set; }

    /// <summary>Shuffle agent order every cycle.</summary>
    [SerializeOrder(4)]
    public bool ShuffleEachCycle { get; set; }

    /// <summary>Assign to the first agent who replies.</summary>
    [SerializeOrder(5)]
    public bool AutoAssignFirstReplier { get; set; }

    /// <summary>Maximum unanswered conversations per agent; <c>0</c> unlimited.</summary>
    [SerializeOrder(6)]
    public int MaxUnrepliedPerAgent { get; set; }

    /// <summary>Returning customers stay with their previous agent.</summary>
    [SerializeOrder(7)]
    public bool KeepReturningCustomerAgent { get; set; }

    /// <summary>Routing pool.</summary>
    [SerializeOrder(8)]
    public RoutingAgentWire[] Agents { get; set; } = [];

    /// <summary>Returns <see langword="true"/> when every bounded member is within its wire bound.</summary>
    /// <returns>Whether this instance is within bounds.</returns>
    public bool IsWithinBounds()
    {
        if (!WireBounds.Within(this.Agents, MaxAgents))
        {
            return false;
        }

        for (int i = 0; i < this.Agents.Length; i++)
        {
            if (this.Agents[i] is null)
            {
                return false;
            }
        }

        return true;
    }
}
