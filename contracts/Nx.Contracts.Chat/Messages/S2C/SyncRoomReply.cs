// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Messages.S2C;

/// <summary>
/// Reply to <see cref="C2S.SyncRoom"/> carrying state-based delta rows and current room head sequence.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncRoomReply : PacketBase<SyncRoomReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SyncRoomReply;

    /// <summary>
    /// Most ids <see cref="HiddenMessageIds"/> carries; with more, the reply has <see cref="HasMore"/> set and the
    /// client replaces its local copy.
    /// </summary>
    public const int MaxHiddenMessageIds = 1000;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>
    /// <see langword="true"/> when more changes than the requested limit existed: <see cref="Messages"/> is then
    /// the newest page, not a contiguous delta, and the client replaces its local copy.
    /// </summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }

    /// <summary>Messages returned in ascending <see cref="MessageWire.RoomSeq"/> order.</summary>
    [SerializeOrder(3)]
    public MessageWire[] Messages { get; set; } = [];

    /// <summary>The caller cleared the room's history up to this sequence; 0 when never.</summary>
    [SerializeOrder(4)]
    public long ClearedUpToSeq { get; set; }

    /// <summary>
    /// Messages the caller hid at or above <see cref="C2S.SyncRoom.LowestHeldSeq"/>, also when <see cref="HasMore"/>; empty when
    /// there are more than <see cref="MaxHiddenMessageIds"/>.
    /// </summary>
    [SerializeOrder(5)]
    public Guid[] HiddenMessageIds { get; set; } = [];
}
