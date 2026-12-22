// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.C2S;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Socket.Abstractions;

namespace Nx.Socket.Omnichannel;

/// <summary>Conversation routing and agent availability.</summary>
internal sealed class RoutingSocketClient : IRoutingSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public RoutingSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<ListAgentAvailabilityOutcome> ListAgentAvailabilityAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListAgentAvailability, ListAgentAvailabilityReply, ListAgentAvailabilityOutcome>(
            static _ => { },
            static reply => new ListAgentAvailabilityOutcome(reply.Status, CopyAgentAvailability(reply.Agents)),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SetAgentAvailabilityAsync(Guid memberId, AgentAvailability availability, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetAgentAvailability>(req => PopulateSetAgentAvailability(req, memberId, availability), ct);

    /// <inheritdoc />
    public IDisposable SubscribeAgentAvailabilityChanged(Action<AgentAvailabilitySnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<AgentAvailabilityChangedEvent>(pkt => callback(CopyAgentAvailability(pkt.Agent)));
    }

    internal static void PopulateSetAgentAvailability(SetAgentAvailability req, Guid memberId, AgentAvailability availability)
    {
        req.MemberId = memberId;
        req.Availability = availability;
    }

    internal static AgentAvailabilitySnapshot CopyAgentAvailability(AgentAvailabilityWire wire)
        => new(wire.MemberId, wire.Availability, wire.IsOnline, wire.Unreplied);

    internal static AgentAvailabilitySnapshot[] CopyAgentAvailability(AgentAvailabilityWire[]? wire)
    {
        if (wire is not { Length: > 0 })
        {
            return [];
        }

        List<AgentAvailabilitySnapshot> rows = new(wire.Length);
        foreach (AgentAvailabilityWire row in wire)
        {
            if (row is not null)
            {
                rows.Add(CopyAgentAvailability(row));
            }
        }

        return [.. rows];
    }

    /// <inheritdoc />
    public Task<GetRoutingSettingsOutcome> GetRoutingSettingsAsync(Guid channelAccountId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetRoutingSettings, GetRoutingSettingsReply, GetRoutingSettingsOutcome>(
            req => PopulateChannelAccountId(req, channelAccountId),
            static reply => new GetRoutingSettingsOutcome(reply.Status, CopyRoutingSettings(reply.Settings)),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoutingSettingsAsync(
        RoutingSettingsSnapshot settings,
        bool applyNewWeightsNow,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return _channel.SendMutationAsync<SetRoutingSettings>(req => PopulateSetRoutingSettings(req, settings, applyNewWeightsNow), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> ResetRoutingCycleAsync(Guid channelAccountId, CancellationToken ct = default)
        => _channel.SendMutationAsync<ResetRoutingCycle>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public IDisposable SubscribeRoutingSettingsChanged(Action<Guid> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<RoutingSettingsChangedEvent>(pkt => callback(pkt.ChannelAccountId));
    }

    internal static void PopulateChannelAccountId(GetRoutingSettings req, Guid channelAccountId)
        => req.ChannelAccountId = channelAccountId;

    internal static void PopulateChannelAccountId(ResetRoutingCycle req, Guid channelAccountId)
        => req.ChannelAccountId = channelAccountId;

    internal static void PopulateSetRoutingSettings(SetRoutingSettings req, RoutingSettingsSnapshot settings, bool applyNewWeightsNow)
    {
        RoutingSettingsWire wire = new()
        {
            ChannelAccountId = settings.ChannelAccountId,
            Mode = settings.Mode,
            OnlinePolicy = settings.OnlinePolicy,
            Visibility = settings.Visibility,
            ShuffleEachCycle = settings.ShuffleEachCycle,
            AutoAssignFirstReplier = settings.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = settings.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = settings.KeepReturningCustomerAgent,
            EscalateUnreadAfterMinutes = settings.EscalateUnreadAfterMinutes,
            EscalationMaxExtraAgents = settings.EscalationMaxExtraAgents,
            UseWorkingHours = settings.UseWorkingHours,
            UtcOffsetMinutes = settings.UtcOffsetMinutes,
            OffHoursPolicy = settings.OffHoursPolicy,
        };

        WorkingDayWire[] days = new WorkingDayWire[settings.WorkingDays.Count];
        for (int i = 0; i < days.Length; i++)
        {
            WorkingDaySnapshot d = settings.WorkingDays[i];
            days[i] = new WorkingDayWire { DayOfWeek = d.DayOfWeek, StartMinute = d.StartMinute, EndMinute = d.EndMinute };
        }

        RoutingAgentWire[] agents = new RoutingAgentWire[settings.Agents.Count];
        for (int i = 0; i < agents.Length; i++)
        {
            RoutingAgentSnapshot a = settings.Agents[i];
            agents[i] = new RoutingAgentWire { MemberId = a.MemberId, Weight = a.Weight, SortOrder = a.SortOrder };
        }

        wire.WorkingDays = days;
        wire.Agents = agents;
        req.Settings = wire;
        req.ApplyNewWeightsNow = applyNewWeightsNow;
    }

    internal static RoutingSettingsSnapshot CopyRoutingSettings(RoutingSettingsWire? wire)
    {
        if (wire is null)
        {
            return new RoutingSettingsSnapshot();
        }

        WorkingDaySnapshot[] days = [];
        if (wire.WorkingDays is { Length: > 0 })
        {
            days = new WorkingDaySnapshot[wire.WorkingDays.Length];
            for (int i = 0; i < days.Length; i++)
            {
                WorkingDayWire d = wire.WorkingDays[i];
                days[i] = new WorkingDaySnapshot(d.DayOfWeek, d.StartMinute, d.EndMinute);
            }
        }

        RoutingAgentSnapshot[] agents = [];
        if (wire.Agents is { Length: > 0 })
        {
            agents = new RoutingAgentSnapshot[wire.Agents.Length];
            for (int i = 0; i < agents.Length; i++)
            {
                RoutingAgentWire a = wire.Agents[i];
                agents[i] = new RoutingAgentSnapshot(a.MemberId, a.Weight, a.SortOrder);
            }
        }

        return new RoutingSettingsSnapshot
        {
            ChannelAccountId = wire.ChannelAccountId,
            Mode = wire.Mode,
            OnlinePolicy = wire.OnlinePolicy,
            Visibility = wire.Visibility,
            ShuffleEachCycle = wire.ShuffleEachCycle,
            AutoAssignFirstReplier = wire.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = wire.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = wire.KeepReturningCustomerAgent,
            EscalateUnreadAfterMinutes = wire.EscalateUnreadAfterMinutes,
            EscalationMaxExtraAgents = wire.EscalationMaxExtraAgents,
            UseWorkingHours = wire.UseWorkingHours,
            UtcOffsetMinutes = wire.UtcOffsetMinutes,
            WorkingDays = days,
            OffHoursPolicy = wire.OffHoursPolicy,
            Agents = agents,
        };
    }
}
