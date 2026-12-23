// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.C2S;

/// <summary>
/// Requests state-based timeline catch-up (<c>mod_seq &gt; SinceModSeq</c>) for a room.
/// </summary>
[Packet]
[PacketIdempotent]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncRoom : PacketBase<SyncRoom>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SyncRoom;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Last applied modification sequence on this client.</summary>
    [SerializeOrder(1)]
    public long SinceModSeq { get; set; }

    /// <summary>Maximum number of messages requested (server clamps to <c>1..500</c>).</summary>
    [SerializeOrder(2)]
    public int Limit { get; set; }

    /// <summary>
    /// Lowest room sequence this client has stored for the room, or 0 when it holds nothing: the reply names the
    /// messages hidden by the caller from there up.
    /// </summary>
    [SerializeOrder(3)]
    public long LowestHeldSeq { get; set; }
}
