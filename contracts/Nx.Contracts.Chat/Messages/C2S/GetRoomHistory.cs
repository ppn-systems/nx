// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.C2S;

/// <summary>
/// Requests older messages in a room strictly before <see cref="BeforeRoomSeq"/> (keyset pagination).
/// </summary>
[Packet]
[PacketIdempotent]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetRoomHistory : PacketBase<GetRoomHistory>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.GetRoomHistory;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Exclusive upper bound room sequence (use <c>long.MaxValue</c> or <c>0</c> for latest).</summary>
    [SerializeOrder(1)]
    public long BeforeRoomSeq { get; set; }

    /// <summary>Maximum number of messages requested (server clamps to <c>1..200</c>).</summary>
    [SerializeOrder(2)]
    public int Limit { get; set; }

    /// <summary>
    /// Message to read the page around, or empty for ordinary paging. When set, <see cref="BeforeRoomSeq"/> is ignored.
    /// </summary>
    [SerializeOrder(3)]
    public Guid AroundMessageId { get; set; }
}
