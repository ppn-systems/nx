// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Models;

namespace Nx.UI.Core.Channels;

/// <summary>
/// The single client switch for outbound actions (send, attach, react, recall, forward-target) on a group conversation.
/// A later reply prompt changes this one method (to a capability- and permission-driven rule); nothing else needs to learn about groups.
/// </summary>
public static class GroupConversationPolicy
{
    /// <summary>Returns <see langword="true"/> when the client may send, react to or recall in <paramref name="room"/>.</summary>
    public static bool AllowsOutbound(ConversationRoomItem room)
    {
        System.ArgumentNullException.ThrowIfNull(room);
        return !room.IsGroup;
    }
}
