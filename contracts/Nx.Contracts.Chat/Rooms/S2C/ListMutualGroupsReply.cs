// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Rooms.S2C;

/// <summary>
/// Server reply carrying mutual groups shared with a peer member.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListMutualGroupsReply : PacketBase<ListMutualGroupsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListMutualGroupsReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Peer member identifier.</summary>
    [SerializeOrder(1)]
    public Guid PeerMemberId { get; set; }

    /// <summary>Mutual group summaries.</summary>
    [SerializeOrder(2)]
    public MutualGroupWire[] Rooms { get; set; } = [];
}
