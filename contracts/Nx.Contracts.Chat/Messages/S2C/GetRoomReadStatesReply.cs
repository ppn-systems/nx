// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Messages.S2C;

/// <summary>
/// Server reply carrying the other members' read positions. Small rooms carry parallel <c>MemberIds</c>/<c>ReadSeqs</c>; large rooms are aggregate and carry <c>ReadSeqs</c> only.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetRoomReadStatesReply : PacketBase<GetRoomReadStatesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.GetRoomReadStatesReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary><see langword="false"/> when the organization disabled read receipts; arrays are then empty.</summary>
    [SerializeOrder(2)]
    public bool ReceiptsEnabled { get; set; }

    /// <summary><see langword="true"/> for large rooms: <c>MemberIds</c> is empty and only <c>ReadSeqs</c> is populated.</summary>
    [SerializeOrder(3)]
    public bool IsAggregate { get; set; }

    /// <summary>Other members, parallel to <c>ReadSeqs</c> (empty when aggregate).</summary>
    [SerializeOrder(4)]
    public Guid[] MemberIds { get; set; } = [];

    /// <summary>Other members' last read room sequences.</summary>
    [SerializeOrder(5)]
    public long[] ReadSeqs { get; set; } = [];
}
