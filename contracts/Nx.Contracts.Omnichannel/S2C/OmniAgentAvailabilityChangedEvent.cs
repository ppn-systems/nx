// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Unsolicited server push reporting an agent availability change.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniAgentAvailabilityChangedEvent : PacketBase<OmniAgentAvailabilityChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.OmniAgentAvailabilityChangedEvent;

    /// <summary>Updated agent row.</summary>
    [SerializeOrder(0)]
    public OmniAgentAvailabilityWire Agent { get; set; } = new();
}
