// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Chat;

/// <summary>
/// Role of a member inside a chat room.
/// </summary>
public enum RoomMemberRole : short
{
    /// <summary>Standard room participant.</summary>
    Member = 1,

    /// <summary>Room moderator who can manage members, pins, and removals.</summary>
    Moderator = 2,

    /// <summary>Room owner with full room management authority.</summary>
    Owner = 3,
}
