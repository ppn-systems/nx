// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Messages.S2C;

/// <summary>
/// Server reply carrying messages matching a room search query.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SearchRoomMessagesReply : PacketBase<SearchRoomMessagesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SearchRoomMessagesReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Matching messages ordered newest first.</summary>
    [SerializeOrder(2)]
    public MessageWire[] Messages { get; set; } = [];
}
