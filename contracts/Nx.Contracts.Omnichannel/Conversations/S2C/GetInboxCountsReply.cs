// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetInboxCounts"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetInboxCountsReply : PacketBase<GetInboxCountsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetInboxCountsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Single customers who wait for a reply.</summary>
    [SerializeOrder(1)]
    public int NotAnswered { get; set; }

    /// <summary>Conversations unread for the caller.</summary>
    [SerializeOrder(2)]
    public int Unread { get; set; }

    /// <summary>Conversations assigned to nobody.</summary>
    [SerializeOrder(3)]
    public int Unassigned { get; set; }
}
