// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Oversee.C2S;

/// <summary>
/// Requests an audited page of messages strictly before <see cref="BeforeRoomSeq"/> in a non-member channel.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ReadOverseeRoomHistory : PacketBase<ReadOverseeRoomHistory>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ReadOverseeRoomHistory;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Exclusive upper bound room sequence (<c>0</c> or less requests the newest page).</summary>
    [SerializeOrder(1)]
    public long BeforeRoomSeq { get; set; }

    /// <summary>Maximum number of messages requested (server clamps to <c>1..200</c>).</summary>
    [SerializeOrder(2)]
    public int Limit { get; set; }
}
