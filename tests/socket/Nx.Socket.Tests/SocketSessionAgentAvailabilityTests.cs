// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.C2S;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionAgentAvailabilityTests
{
    [Fact]
    public void Opcodes_MatchContract()
    {
        Assert.Equal((ushort)0x4024, ListAgentAvailability.StaticOpCode);
        Assert.Equal((ushort)0x4025, ListAgentAvailabilityReply.StaticOpCode);
        Assert.Equal((ushort)0x4026, SetAgentAvailability.StaticOpCode);
        Assert.Equal((ushort)0x4804, AgentAvailabilityChangedEvent.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ListAgentAvailability, ListAgentAvailability.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ListAgentAvailabilityReply, ListAgentAvailabilityReply.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.SetAgentAvailability, SetAgentAvailability.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.AgentAvailabilityChangedEvent, AgentAvailabilityChangedEvent.StaticOpCode);
    }

    [Fact]
    public void PopulateSetAgentAvailability_RoundTripsMemberAndStatus()
    {
        using SetAgentAvailability req = new();
        RoutingSocketClient.PopulateSetAgentAvailability(req, Guid.Empty, AgentAvailability.Away);
        using SetAgentAvailability copy = SetAgentAvailability.Deserialize(req.Serialize());
        Assert.Equal(Guid.Empty, copy.MemberId);
        Assert.Equal(AgentAvailability.Away, copy.Availability);
    }

    [Fact]
    public void CopyAgentAvailability_MapsEveryField()
    {
        Guid id = Guid.CreateVersion7();
        AgentAvailabilityWire wire = new() { MemberId = id, Availability = AgentAvailability.Locked, IsOnline = true, Unreplied = 7 };

        Nx.Socket.Omnichannel.AgentAvailabilitySnapshot single = RoutingSocketClient.CopyAgentAvailability(wire);
        Assert.Equal(new Nx.Socket.Omnichannel.AgentAvailabilitySnapshot(id, AgentAvailability.Locked, true, 7), single);

        Nx.Socket.Omnichannel.AgentAvailabilitySnapshot[] many = RoutingSocketClient.CopyAgentAvailability([wire, null!]);
        Assert.Equal(single, Assert.Single(many));
    }

    [Fact]
    public void CopyAgentAvailability_NullOrEmptyGivesEmpty()
    {
        Assert.Empty(RoutingSocketClient.CopyAgentAvailability((AgentAvailabilityWire[]?)null));
        Assert.Empty(RoutingSocketClient.CopyAgentAvailability([]));
    }
}
