// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Oversee.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListOverseeRooms"/> carrying a page of reviewable rooms.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOverseeRoomsReply : PacketBase<ListOverseeRoomsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListOverseeRoomsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whether more rooms exist after the last returned item.</summary>
    [SerializeOrder(1)]
    public bool HasMore { get; set; }

    /// <summary>Reviewable rooms ordered by room identifier.</summary>
    [SerializeOrder(2)]
    public OverseeRoomWire[] Rooms { get; set; } = [];
}
