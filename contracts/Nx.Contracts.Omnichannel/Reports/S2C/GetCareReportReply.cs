// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Reports.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetCareReport"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetCareReportReply : PacketBase<GetCareReportReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetCareReportReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Conversations that are open now.</summary>
    [SerializeOrder(1)]
    public int OpenNow { get; set; }

    /// <summary>Open conversations with no assigned agent now.</summary>
    [SerializeOrder(2)]
    public int UnassignedNow { get; set; }

    /// <summary>Conversations whose customer is waiting for a reply now.</summary>
    [SerializeOrder(3)]
    public int WaitingNow { get; set; }

    /// <summary>When the longest present wait began, Unix milliseconds; 0 when nobody waits.</summary>
    [SerializeOrder(4)]
    public long LongestWaitSinceAtUnixMs { get; set; }

    /// <summary>The figures of the whole period.</summary>
    [SerializeOrder(5)]
    public CareFiguresWire Totals { get; set; } = new();

    /// <summary>The same figures for every day of the period, oldest first, empty days included.</summary>
    [SerializeOrder(6)]
    public CareDayWire[] Days { get; set; } = [];

    /// <summary>One row per member with a reply or an answered wait in the period, or a conversation assigned now.</summary>
    [SerializeOrder(7)]
    public CareMemberWire[] Members { get; set; } = [];

    /// <summary>Whether members were left out because there are too many.</summary>
    [SerializeOrder(8)]
    public bool MembersTruncated { get; set; }
}
