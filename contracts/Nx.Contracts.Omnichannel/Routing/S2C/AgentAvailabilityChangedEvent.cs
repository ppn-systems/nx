// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Routing.S2C;

/// <summary>
/// Unsolicited server push reporting an agent availability change.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AgentAvailabilityChangedEvent : PacketBase<AgentAvailabilityChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.AgentAvailabilityChangedEvent;

    /// <summary>Updated agent row.</summary>
    [SerializeOrder(0)]
    public AgentAvailabilityWire Agent { get; set; } = new();
}
