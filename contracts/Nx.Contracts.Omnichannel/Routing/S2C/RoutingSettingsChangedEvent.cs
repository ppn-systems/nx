// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Routing.S2C;

/// <summary>
/// Unsolicited server push reporting changed routing settings; the client refetches.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoutingSettingsChangedEvent : PacketBase<RoutingSettingsChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.RoutingSettingsChangedEvent;

    /// <summary>Affected channel account.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }
}
