// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Polls.S2C;

/// <summary>
/// Unsolicited push of a poll's current counts. It is an event although its opcode is below <c>0x2800</c>, where the poll verbs live. A push to a room carries no choice; the voter's other connections receive theirs.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PollChangedEvent : PacketBase<PollChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.PollChangedEvent;

    /// <summary>Room of the poll.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Message that carries the poll.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>The poll, one element.</summary>
    [SerializeOrder(2)]
    public PollWire[] Polls { get; set; } = [];
}
