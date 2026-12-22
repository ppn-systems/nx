// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.C2S;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<GetRoutingSettingsOutcome> GetRoutingSettingsAsync(Guid channelAccountId, CancellationToken ct = default)
        => this.RequestPooledAsync<GetRoutingSettings, GetRoutingSettingsReply, GetRoutingSettingsOutcome>(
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
        return this.SendMutationAsync<SetRoutingSettings>(req => PopulateSetRoutingSettings(req, settings, applyNewWeightsNow), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> ResetRoutingCycleAsync(Guid channelAccountId, CancellationToken ct = default)
        => this.SendMutationAsync<ResetRoutingCycle>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public IDisposable SubscribeRoutingSettingsChanged(Action<Guid> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<RoutingSettingsChangedEvent>(pkt => callback(pkt.ChannelAccountId));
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
