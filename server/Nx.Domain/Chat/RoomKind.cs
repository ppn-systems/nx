// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Chat;

/// <summary>
/// Kind of internal chat room.
/// </summary>
public enum RoomKind : short
{
    /// <summary>1-1 direct message room between two members of the same organization.</summary>
    Direct = 1,

    /// <summary>Organization-wide discoverable public channel.</summary>
    PublicChannel = 2,

    /// <summary>Invite-only private channel (including group chats).</summary>
    PrivateChannel = 3,
}
