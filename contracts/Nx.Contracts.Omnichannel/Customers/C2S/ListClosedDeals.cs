// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Reads one page of the deals won or lost in the last 30 days, of customers the caller may see, newest first.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListClosedDeals : PacketBase<ListClosedDeals>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListClosedDeals;

    /// <summary>Won or lost.</summary>
    [SerializeOrder(0)]
    public DealOutcome Outcome { get; set; }

    /// <summary>Only deals of this pipeline; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(1)]
    public Guid PipelineId { get; set; }

    /// <summary>Only the caller's own, as for the list of customers.</summary>
    [SerializeOrder(2)]
    public bool Mine { get; set; }

    /// <summary>Deal of the last row of the previous page; <see cref="Guid.Empty"/> = the first page.</summary>
    [SerializeOrder(3)]
    public Guid AfterDealId { get; set; }

    /// <summary>When that deal was closed, in Unix milliseconds.</summary>
    [SerializeOrder(4)]
    public long AfterClosedAtUnixMs { get; set; }

    /// <summary>Most rows wanted; at most 50 are returned, and <c>0</c> means 50.</summary>
    [SerializeOrder(5)]
    public int Limit { get; set; }
}
