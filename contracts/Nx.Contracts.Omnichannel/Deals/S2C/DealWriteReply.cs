// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Deals.S2C;

/// <summary>
/// Reply to every write of one deal.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DealWriteReply : PacketBase<DealWriteReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.DealWriteReply;

    /// <summary>Operation outcome status; <c>Stale</c> when the write was based on an older version.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The deal after the write, or as it stands when the write was refused as stale or because another deal is open; otherwise empty.</summary>
    [SerializeOrder(1)]
    public DealWire[] Deals { get; set; } = [];
}
