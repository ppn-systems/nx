// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Chat;

/// <summary>
/// Room-list or read-state change pushed to a member's live devices.
/// </summary>
public enum RoomListChangeKind : byte
{
    /// <summary>Member joined or was added to a room.</summary>
    Joined = 1,

    /// <summary>Member left or was removed from a room.</summary>
    Left = 2,

    /// <summary>Member's read cursor or mention count updated.</summary>
    ReadStateUpdated = 3,

    /// <summary>Room metadata updated.</summary>
    MetadataUpdated = 4,
}
