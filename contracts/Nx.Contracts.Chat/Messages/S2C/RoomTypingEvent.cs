// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.S2C;

/// <summary>
/// Ephemeral push telling room members that another member started or stopped typing.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomTypingEvent : PacketBase<RoomTypingEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RoomTypingEvent;

    /// <summary>Room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Typing member.</summary>
    [SerializeOrder(1)]
    public Guid MemberId { get; set; }

    /// <summary>Whether the member is typing.</summary>
    [SerializeOrder(2)]
    public bool IsTyping { get; set; }
}
