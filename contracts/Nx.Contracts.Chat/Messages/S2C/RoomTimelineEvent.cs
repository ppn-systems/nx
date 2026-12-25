// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.S2C;

/// <summary>
/// Unsolicited server push delivering a committed timeline event to live members in <c>r:{organization}:{room}</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomTimelineEvent : PacketBase<RoomTimelineEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RoomTimelineEvent;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Assigned monotonic room sequence for this timeline change.</summary>
    [SerializeOrder(1)]
    public long RoomSeq { get; set; }

    /// <summary>Timeline event kind.</summary>
    [SerializeOrder(2)]
    public RoomTimelineEventKind Kind { get; set; } = RoomTimelineEventKind.MessageCreated;

    /// <summary>Full current message snapshot for this event.</summary>
    [SerializeOrder(3)]
    public MessageWire Message { get; set; } = new();

    /// <summary>
    /// Writer of the message this one quotes, set on the push that announces a new message.
    /// <see cref="Guid.Empty"/> without a quote, when that writer's personal data was erased, and on every other push.
    /// </summary>
    [SerializeOrder(4)]
    public Guid QuotedSenderMemberId { get; set; }
}
