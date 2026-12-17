// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Chat;

/// <summary>
/// Posting policy configured on a chat room.
/// </summary>
public enum RoomPostPolicy : short
{
    /// <summary>All room members can post messages.</summary>
    AllMembers = 0,

    /// <summary>Only room moderators and owners can post messages.</summary>
    ModeratorsOnly = 1,
}
