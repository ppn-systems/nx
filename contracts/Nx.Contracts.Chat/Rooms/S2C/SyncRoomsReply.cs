// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Rooms.S2C;

/// <summary>
/// Reply to <see cref="C2S.SyncRooms"/> carrying the caller's room summaries.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncRoomsReply : PacketBase<SyncRoomsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SyncRoomsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Authoritative room summaries for the authenticated member.</summary>
    [SerializeOrder(1)]
    public RoomSummaryWire[] Rooms { get; set; } = [];
}
