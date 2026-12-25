// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.C2S;

/// <summary>
/// Clears a room's history, a direct chat's too, for every member up to <see cref="UpToRoomSeq"/>, the position the caller saw. It cannot be undone.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ClearRoomHistoryForEveryone : PacketBase<ClearRoomHistoryForEveryone>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ClearRoomHistoryForEveryone;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Room sequence up to which messages are cleared for everybody.</summary>
    [SerializeOrder(1)]
    public long UpToRoomSeq { get; set; }
}
