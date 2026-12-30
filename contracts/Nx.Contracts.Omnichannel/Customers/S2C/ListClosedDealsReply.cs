// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Customers.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListClosedDeals"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListClosedDealsReply : PacketBase<ListClosedDealsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListClosedDealsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The page; the deal of a row is the closed one.</summary>
    [SerializeOrder(1)]
    public CustomerWire[] Customers { get; set; } = [];

    /// <summary>Whether more deals follow this page.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }
}
