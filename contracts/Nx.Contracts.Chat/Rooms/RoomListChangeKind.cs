// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Wire representation of a member room-list or read-state change event kind.
/// </summary>
public enum RoomListChangeKind : byte
{
    /// <summary>Member joined or was added to a room.</summary>
    Joined = 1,

    /// <summary>Member left or was removed from a room.</summary>
    Left = 2,

    /// <summary>Member's read cursor or mention badge count changed on another device.</summary>
    ReadStateUpdated = 3,

    /// <summary>Room metadata (name, topic, or policy) was updated.</summary>
    MetadataUpdated = 4,

    /// <summary>Room was deleted or archived by an owner/administrator.</summary>
    RoomDeleted = 5,

    /// <summary>
    /// Another connection of the member hid a message or cleared the room's history: a device that holds rows of the
    /// room syncs it. Only the member's own connections are told.
    /// </summary>
    HistoryHidden = 6,
}
