// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.C2S;

/// <summary>
/// Advances the caller's monotonic read cursor in a room. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[PacketIdempotent]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MarkRoomRead : PacketBase<MarkRoomRead>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.MarkRoomRead;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Highest room sequence read by the caller (server clamps to <c>room.last_seq</c>).</summary>
    [SerializeOrder(1)]
    public long UpToRoomSeq { get; set; }
}
