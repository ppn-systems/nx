// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Promotes or demotes a room member's role inside a group or channel.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetRoomMemberRole : PacketBase<SetRoomMemberRole>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetRoomMemberRole;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Target member identifier.</summary>
    [SerializeOrder(1)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Assigned room role.</summary>
    [SerializeOrder(2)]
    public RoomMemberRole Role { get; set; } = RoomMemberRole.Member;
}
