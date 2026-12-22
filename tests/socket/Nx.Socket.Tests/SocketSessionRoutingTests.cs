// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.C2S;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionRoutingTests
{
    private static RoutingSettingsWire Sample(Guid accountId, Guid m1, Guid m2)
        => new()
        {
            ChannelAccountId = accountId,
            Mode = RoutingMode.LoadBalanced,
            OnlinePolicy = OnlinePolicy.PreferOnline,
            Visibility = VisibilityMode.AssignedOnly,
            ShuffleEachCycle = true,
            AutoAssignFirstReplier = true,
            MaxUnrepliedPerAgent = 25,
            KeepReturningCustomerAgent = true,
            EscalateUnreadAfterMinutes = 15,
            EscalationMaxExtraAgents = 2,
            UseWorkingHours = true,
            UtcOffsetMinutes = 420,
            WorkingDays = [new WorkingDayWire { DayOfWeek = 1, StartMinute = 480, EndMinute = 1020 }],
            OffHoursPolicy = OffHoursPolicy.Queue,
            Agents =
            [
                new RoutingAgentWire { MemberId = m1, Weight = 3, SortOrder = 0 },
                new RoutingAgentWire { MemberId = m2, Weight = 7, SortOrder = 1 },
            ],
        };

    [Fact]
    public void GetRoutingSettings_PopulatesAndMapsEveryField()
    {
        Assert.Equal(OmnichannelOpCode.GetRoutingSettings, GetRoutingSettings.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.GetRoutingSettingsReply, GetRoutingSettingsReply.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using GetRoutingSettings req = new();
        RoutingSocketClient.PopulateChannelAccountId(req, id);
        using GetRoutingSettings copy = GetRoutingSettings.Deserialize(req.Serialize());
        Assert.Equal(id, copy.ChannelAccountId);

        Guid m1 = Guid.CreateVersion7();
        Guid m2 = Guid.CreateVersion7();
        using GetRoutingSettingsReply reply = new() { Status = OpStatus.Ok, Settings = Sample(id, m1, m2) };
        using GetRoutingSettingsReply rc = GetRoutingSettingsReply.Deserialize(reply.Serialize());
        RoutingSettingsSnapshot s = RoutingSocketClient.CopyRoutingSettings(rc.Settings);
        Assert.Equal(id, s.ChannelAccountId);
        Assert.Equal(RoutingMode.LoadBalanced, s.Mode);
        Assert.Equal(OnlinePolicy.PreferOnline, s.OnlinePolicy);
        Assert.Equal(VisibilityMode.AssignedOnly, s.Visibility);
        Assert.True(s.ShuffleEachCycle);
        Assert.True(s.AutoAssignFirstReplier);
        Assert.Equal(25, s.MaxUnrepliedPerAgent);
        Assert.True(s.KeepReturningCustomerAgent);
        Assert.Equal(15, s.EscalateUnreadAfterMinutes);
        Assert.Equal(2, s.EscalationMaxExtraAgents);
        Assert.True(s.UseWorkingHours);
        Assert.Equal((short)420, s.UtcOffsetMinutes);
        Assert.Equal(new WorkingDaySnapshot(1, 480, 1020), Assert.Single(s.WorkingDays));
        Assert.Equal(OffHoursPolicy.Queue, s.OffHoursPolicy);
        Assert.Equal(2, s.Agents.Count);
        Assert.Equal(new RoutingAgentSnapshot(m2, 7, 1), s.Agents[1]);
        Assert.Empty(RoutingSocketClient.CopyRoutingSettings(null).Agents);
    }

    [Fact]
    public void SetRoutingSettings_RoundTripsEveryField()
    {
        Assert.Equal(OmnichannelOpCode.SetRoutingSettings, SetRoutingSettings.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        Guid m1 = Guid.CreateVersion7();
        Guid m2 = Guid.CreateVersion7();
        RoutingSettingsSnapshot snapshot = RoutingSocketClient.CopyRoutingSettings(Sample(id, m1, m2));

        using SetRoutingSettings req = new();
        RoutingSocketClient.PopulateSetRoutingSettings(req, snapshot, true);
        using SetRoutingSettings copy = SetRoutingSettings.Deserialize(req.Serialize());
        Assert.True(copy.ApplyNewWeightsNow);
        RoutingSettingsSnapshot back = RoutingSocketClient.CopyRoutingSettings(copy.Settings);

        Assert.Equal(snapshot.ChannelAccountId, back.ChannelAccountId);
        Assert.Equal(snapshot.Mode, back.Mode);
        Assert.Equal(snapshot.OnlinePolicy, back.OnlinePolicy);
        Assert.Equal(snapshot.Visibility, back.Visibility);
        Assert.Equal(snapshot.ShuffleEachCycle, back.ShuffleEachCycle);
        Assert.Equal(snapshot.AutoAssignFirstReplier, back.AutoAssignFirstReplier);
        Assert.Equal(snapshot.MaxUnrepliedPerAgent, back.MaxUnrepliedPerAgent);
        Assert.Equal(snapshot.KeepReturningCustomerAgent, back.KeepReturningCustomerAgent);
        Assert.Equal(snapshot.EscalateUnreadAfterMinutes, back.EscalateUnreadAfterMinutes);
        Assert.Equal(snapshot.EscalationMaxExtraAgents, back.EscalationMaxExtraAgents);
        Assert.Equal(snapshot.UseWorkingHours, back.UseWorkingHours);
        Assert.Equal(snapshot.UtcOffsetMinutes, back.UtcOffsetMinutes);
        Assert.Equal(snapshot.WorkingDays, back.WorkingDays);
        Assert.Equal(snapshot.OffHoursPolicy, back.OffHoursPolicy);
        Assert.Equal(snapshot.Agents, back.Agents);
    }

    [Fact]
    public void ResetRoutingCycle_PopulatesChannelAccountId()
    {
        Assert.Equal(OmnichannelOpCode.ResetRoutingCycle, ResetRoutingCycle.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.RoutingSettingsChangedEvent, RoutingSettingsChangedEvent.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using ResetRoutingCycle req = new();
        RoutingSocketClient.PopulateChannelAccountId(req, id);
        using ResetRoutingCycle copy = ResetRoutingCycle.Deserialize(req.Serialize());
        Assert.Equal(id, copy.ChannelAccountId);
    }
}
