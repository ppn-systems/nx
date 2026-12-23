// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Administration.C2S;

/// <summary>
/// Removes a member from a channel on an administrator's authority. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RemoveAdministeredRoomMember : PacketBase<RemoveAdministeredRoomMember>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RemoveAdministeredRoomMember;

    /// <summary>Target channel.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>A member of that channel.</summary>
    [SerializeOrder(1)]
    public Guid MemberId { get; set; }
}
