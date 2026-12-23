// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Contracts.Chat.Administration.C2S;

/// <summary>
/// Appoints a member of a channel as an owner or makes them a plain member. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetAdministeredRoomRole : PacketBase<SetAdministeredRoomRole>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetAdministeredRoomRole;

    /// <summary>Target channel.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>A member of that channel.</summary>
    [SerializeOrder(1)]
    public Guid MemberId { get; set; }

    /// <summary><see cref="RoomMemberRole.Owner"/> or <see cref="RoomMemberRole.Member"/>.</summary>
    [SerializeOrder(2)]
    public RoomMemberRole Role { get; set; } = RoomMemberRole.Member;
}
