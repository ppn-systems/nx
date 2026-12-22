// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.S2C;

/// <summary>
/// Unsolicited server push notifying a member's devices (<c>m:{organization}:{member}</c>) of room membership or read-state changes.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomListChangedEvent : PacketBase<RoomListChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RoomListChangedEvent;

    /// <summary>Affected room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Kind of room-list or read-state change.</summary>
    [SerializeOrder(1)]
    public RoomListChangeKind ChangeKind { get; set; } = RoomListChangeKind.Joined;

    /// <summary>Updated read sequence when <see cref="ChangeKind"/> is <see cref="RoomListChangeKind.ReadStateUpdated"/>.</summary>
    [SerializeOrder(2)]
    public long LastReadSeq { get; set; }

    /// <summary>Updated direct mention count when <see cref="ChangeKind"/> is <see cref="RoomListChangeKind.ReadStateUpdated"/>.</summary>
    [SerializeOrder(3)]
    public int MentionCount { get; set; }

    /// <summary>Room metadata version associated with the change.</summary>
    [SerializeOrder(4)]
    public int MetadataVersion { get; set; }
}
