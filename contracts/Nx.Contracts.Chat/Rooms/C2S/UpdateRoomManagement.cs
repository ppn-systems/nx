// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Updates group management policies and disappearing-message settings for a room.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateRoomManagement : PacketBase<UpdateRoomManagement>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.UpdateRoomManagement;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Standard member capability flags.</summary>
    [SerializeOrder(1)]
    public RoomMemberPermissions MemberPermissions { get; set; } = RoomMemberPermissions.All;

    /// <summary>Whether messages from room owner/moderators are highlighted.</summary>
    [SerializeOrder(2)]
    public bool HighlightAdminMessages { get; set; } = true;

    /// <summary>Whether newly joined members can read prior messages.</summary>
    [SerializeOrder(3)]
    public bool AllowNewMemberHistory { get; set; } = true;

    /// <summary>Disappearing message lifetime in seconds (<c>0</c>, <c>86400</c>, <c>604800</c>, or <c>2592000</c>).</summary>
    [SerializeOrder(4)]
    public int DisappearingSeconds { get; set; }
}
