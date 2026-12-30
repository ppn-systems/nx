// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Reads how many customers each filter holds and what each step holds, among those the caller may see.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetCustomerTotals : PacketBase<GetCustomerTotals>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetCustomerTotals;

    /// <summary>Only the caller's own, as for the list.</summary>
    [SerializeOrder(0)]
    public bool Mine { get; set; }

    /// <summary>The end of the caller's day, in Unix milliseconds; within the next 26 hours.</summary>
    [SerializeOrder(1)]
    public long EndOfDayAtUnixMs { get; set; }

    /// <summary>Count only customers whose open or closed deal stands in this pipeline; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(2)]
    public Guid PipelineId { get; set; }
}
