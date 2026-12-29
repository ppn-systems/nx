// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Administration.S2C;

/// <summary>
/// Server reply carrying a page of one channel's members.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAdministeredRoomMembersReply : PacketBase<ListAdministeredRoomMembersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListAdministeredRoomMembersReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Members, ordered by id.</summary>
    [SerializeOrder(1)]
    public RoomMemberWire[] Members { get; set; } = [];

    /// <summary>Whether more members follow.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }
}
