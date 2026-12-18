// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListOmniAgentAvailability"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOmniAgentAvailabilityReply : PacketBase<ListOmniAgentAvailabilityReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListOmniAgentAvailabilityReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Agent availability rows.</summary>
    [SerializeOrder(1)]
    public OmniAgentAvailabilityWire[] Agents { get; set; } = [];
}
