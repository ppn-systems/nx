// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Messages.S2C;

/// <summary>
/// Unsolicited server push delivering a new or updated omnichannel message.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelMessageEvent : PacketBase<ChannelMessageEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelMessageEvent;

    /// <summary>Message payload.</summary>
    [SerializeOrder(0)]
    public ChannelMessageWire Message { get; set; } = new();
}
