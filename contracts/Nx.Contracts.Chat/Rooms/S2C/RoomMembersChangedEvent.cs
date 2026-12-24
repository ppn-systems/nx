// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.S2C;

/// <summary>
/// Unsolicited server push to a room's group (<c>r:{organization}:{room}</c>): who is in the room, or a role in it, changed.
/// It names nobody and gives no reason; a client that has the room open reads the members again.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomMembersChangedEvent : PacketBase<RoomMembersChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RoomMembersChangedEvent;

    /// <summary>Affected room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }
}
