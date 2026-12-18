// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Unsolicited server push delivering a changed conversation summary.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniConversationChangedEvent : PacketBase<OmniConversationChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.OmniConversationChangedEvent;

    /// <summary>Updated conversation.</summary>
    [SerializeOrder(0)]
    public OmniConversationWire Conversation { get; set; } = new();
}
