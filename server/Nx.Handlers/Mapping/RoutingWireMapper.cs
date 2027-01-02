// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Handlers.Mapping;

/// <summary>Maps routing settings and agent availability between the domain and the wire.</summary>
internal static class RoutingWireMapper
{
    public static RoutingSettingsWire ToWire(RoutingSettings settings, IReadOnlyList<RoutingAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(agents);

        RoutingAgentWire[] pool = new RoutingAgentWire[agents.Count];
        for (int i = 0; i < pool.Length; i++)
        {
            pool[i] = new RoutingAgentWire { MemberId = agents[i].MemberId, Weight = agents[i].Weight, SortOrder = agents[i].SortOrder };
        }

        return new RoutingSettingsWire
        {
            ChannelAccountId = settings.ChannelAccountId,
            Mode = settings.Mode,
            OnlinePolicy = settings.OnlinePolicy,
            Visibility = settings.Visibility,
            ShuffleEachCycle = settings.ShuffleEachCycle,
            AutoAssignFirstReplier = settings.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = settings.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = settings.KeepReturningCustomerAgent,
            Agents = pool,
        };
    }

    /// <summary>Maps wire settings to a domain command; a wire weight of <c>0</c> means the default weight <c>1</c>.</summary>
    public static SetRoutingSettingsCommand ToCommand(RoutingSettingsWire? wire, bool applyNewWeightsNow)
    {
        if (wire is null)
        {
            // An empty channel account id fails validation with OpStatus.Invalid.
            return new SetRoutingSettingsCommand(RoutingSettings.CreateDefault(Guid.Empty), [], false);
        }

        RoutingAgentWire[] wireAgents = wire.Agents ?? [];
        List<RoutingAgent> agents = new(wireAgents.Length);
        for (int i = 0; i < wireAgents.Length; i++)
        {
            int weight = wireAgents[i].Weight == 0 ? 1 : wireAgents[i].Weight;
            agents.Add(new RoutingAgent(wireAgents[i].MemberId, weight, wireAgents[i].SortOrder));
        }

        RoutingSettings settings = new()
        {
            ChannelAccountId = wire.ChannelAccountId,
            Mode = wire.Mode,
            OnlinePolicy = wire.OnlinePolicy,
            Visibility = wire.Visibility,
            ShuffleEachCycle = wire.ShuffleEachCycle,
            AutoAssignFirstReplier = wire.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = wire.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = wire.KeepReturningCustomerAgent,
        };
        return new SetRoutingSettingsCommand(settings, agents, applyNewWeightsNow);
    }

    public static AgentAvailabilityWire ToWire(AgentAvailabilityRow row)
        => new()
        {
            MemberId = row.MemberId,
            Availability = row.Availability,
            IsOnline = row.IsOnline,
            Unreplied = row.Unreplied,
        };

    public static AgentAvailabilityWire[] ToWire(IReadOnlyList<AgentAvailabilityRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        AgentAvailabilityWire[] result = new AgentAvailabilityWire[rows.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(rows[i]);
        }

        return result;
    }
}
