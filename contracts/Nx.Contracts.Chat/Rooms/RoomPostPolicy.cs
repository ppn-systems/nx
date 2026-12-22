// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
