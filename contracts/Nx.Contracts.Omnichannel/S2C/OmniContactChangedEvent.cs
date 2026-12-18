// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Unsolicited server push reporting a changed contact.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniContactChangedEvent : PacketBase<OmniContactChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.OmniContactChangedEvent;

    /// <summary>Updated contact.</summary>
    [SerializeOrder(0)]
    public OmniContactWire Contact { get; set; } = new();
}
