// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Synchronizes the caller's authoritative room list, head sequences, and unread/mention counters.
/// </summary>
[Packet]
[PacketIdempotent]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncRooms : PacketBase<SyncRooms>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SyncRooms;
}
