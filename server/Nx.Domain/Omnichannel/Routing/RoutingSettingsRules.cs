// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>
/// Pure validation rules of the routing-settings admin command: allowed ranges for mode, presence policy,
/// pool size and agent weight. Performs no I/O.
/// </summary>
public static class RoutingSettingsRules
{
    /// <summary>Maximum agents in one routing pool.</summary>
    public const int MaxAgents = 200;

    /// <summary>Maximum agent weight.</summary>
    public const int MaxWeight = 100;

    /// <summary>Maximum value of <see cref="RoutingSettings.MaxUnrepliedPerAgent"/>.</summary>
    public const int MaxUnrepliedPerAgentLimit = 10_000;

    /// <summary>Determines whether the settings and agent pool satisfy every admin rule.</summary>
    /// <param name="settings">Routing settings to validate.</param>
    /// <param name="agents">Routing pool to validate.</param>
    /// <returns><see langword="true"/> when the combination may be saved.</returns>
    public static bool IsValid(RoutingSettings settings, IReadOnlyList<RoutingAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(agents);

        if (settings.ChannelAccountId == Guid.Empty
            || !Enum.IsDefined(settings.Mode)
            || !Enum.IsDefined(settings.OnlinePolicy)
            || !Enum.IsDefined(settings.Visibility)
            || settings.MaxUnrepliedPerAgent is < 0 or > MaxUnrepliedPerAgentLimit
            || agents.Count > MaxAgents)
        {
            return false;
        }

        HashSet<Guid> seen = [];
        for (int i = 0; i < agents.Count; i++)
        {
            RoutingAgent agent = agents[i];
            if (agent.MemberId == Guid.Empty || agent.Weight is < 1 or > MaxWeight || !seen.Add(agent.MemberId))
            {
                return false;
            }
        }

        return true;
    }
}
