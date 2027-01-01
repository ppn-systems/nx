// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Paging;

namespace Nx.Contracts.Omnichannel.Customers.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListCustomerBook"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListCustomerBookReply : PacketBase<ListCustomerBookReply>, IPacketStaticOpcode, IPagedReply
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListCustomerBookReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The page, in order.</summary>
    [SerializeOrder(1)]
    public CustomerBookRowWire[] Customers { get; set; } = [];

    /// <summary>Whether more customers follow this page.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }

    /// <summary>What to send as <c>AfterPosition</c> for the next page; opaque to the client.</summary>
    [SerializeOrder(3)]
    public long NextPosition { get; set; }

    /// <summary>How many customers match: on a numbered page up to 10,000; by cursor on the first page up to 1,000, <c>0</c> on later pages.</summary>
    [SerializeOrder(4)]
    public int Total { get; set; }

    /// <summary>Whether more than <see cref="Total"/> match.</summary>
    [SerializeOrder(5)]
    public bool TotalIsMore { get; set; }

    /// <summary>What to send as <c>AfterName</c> for the next page; empty except in the name order.</summary>
    [SerializeOrder(6)]
    public string NextName { get; set; } = string.Empty;
}
