// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.C2S;

/// <summary>
/// Replaces the set of personal conversation labels assigned to a room for the authenticated member.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetRoomConversationLabels : PacketBase<SetRoomConversationLabels>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetRoomConversationLabels;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Label identifiers to assign to the room.</summary>
    [SerializeOrder(1)]
    public Guid[] LabelIds { get; set; } = [];
}
