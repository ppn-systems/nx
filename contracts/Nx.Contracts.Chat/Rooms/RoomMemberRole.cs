// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Wire representation of a member's role inside a chat room.
/// </summary>
public enum RoomMemberRole : byte
{
    /// <summary>Standard room participant.</summary>
    Member = 1,

    /// <summary>Room moderator who can manage members, pins, and removals.</summary>
    Moderator = 2,

    /// <summary>Room owner with full room management authority.</summary>
    Owner = 3,
}
