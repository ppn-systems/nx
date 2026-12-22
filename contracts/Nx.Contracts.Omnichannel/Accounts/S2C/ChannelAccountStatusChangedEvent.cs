// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Accounts.S2C;

/// <summary>
/// Unsolicited server push reporting a channel account status change.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelAccountStatusChangedEvent : PacketBase<ChannelAccountStatusChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelAccountStatusChangedEvent;

    /// <summary>Updated account.</summary>
    [SerializeOrder(0)]
    public ChannelAccountWire Account { get; set; } = new();
}
