// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Oversee.S2C;

/// <summary>
/// Reply to <see cref="C2S.ReadOverseeRoomHistory"/> carrying a page of older messages.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ReadOverseeRoomHistoryReply : PacketBase<ReadOverseeRoomHistoryReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ReadOverseeRoomHistoryReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Whether older messages exist before the earliest item in <see cref="Messages"/>.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }

    /// <summary>Messages returned in ascending <see cref="MessageWire.RoomSeq"/> order.</summary>
    [SerializeOrder(3)]
    public MessageWire[] Messages { get; set; } = [];
}
