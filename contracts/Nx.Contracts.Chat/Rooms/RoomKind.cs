// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Wire representation of a chat room kind.
/// </summary>
public enum RoomKind : byte
{
    /// <summary>1-1 direct message room between two members of the same organization.</summary>
    Direct = 1,

    /// <summary>Organization-wide discoverable public channel.</summary>
    PublicChannel = 2,

    /// <summary>Invite-only private channel (including group chats).</summary>
    PrivateChannel = 3,
}
