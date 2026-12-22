// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Wire representation of a room's posting policy.
/// </summary>
public enum RoomPostPolicy : byte
{
    /// <summary>All room members can post messages.</summary>
    AllMembers = 0,

    /// <summary>Only moderators and owners can post messages (announcement mode).</summary>
    ModeratorsOnly = 1,
}
