// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Reports.C2S;

/// <summary>
/// Reads the customer-care figures of the organization for a period of at most 92 days. Figures cover single customers only; group
/// conversations are not counted.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetCareReport : PacketBase<GetCareReport>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetCareReport;

    /// <summary>Start of the period (inclusive), Unix milliseconds: the start of a day at <see cref="UtcOffsetMinutes"/>.</summary>
    [SerializeOrder(0)]
    public long FromUnixMs { get; set; }

    /// <summary>End of the period (exclusive), Unix milliseconds.</summary>
    [SerializeOrder(1)]
    public long ToUnixMs { get; set; }

    /// <summary>The viewer's offset from UTC in minutes; days are cut at local midnight of this offset.</summary>
    [SerializeOrder(2)]
    public int UtcOffsetMinutes { get; set; }

    /// <summary>One channel account, or <see cref="Guid.Empty"/> for all of them.</summary>
    [SerializeOrder(3)]
    public Guid ChannelAccountId { get; set; }
}
