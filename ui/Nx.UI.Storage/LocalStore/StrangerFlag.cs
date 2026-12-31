// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Storage.LocalStore;

/// <summary>Which stored rooms carry the stranger flag, for both stores.</summary>
internal static class StrangerFlag
{
    /// <returns>The room with its flag changed, or null when the flag it has is right or it is no internal direct chat.</returns>
    public static ConversationRoomItem? Changed(ConversationRoomItem room, IReadOnlySet<Guid> friendMemberIds)
    {
        if (room is not { Section: WorkspaceSection.InternalChat, Kind: ConversationKind.Direct } || room.PeerMemberId == Guid.Empty)
        {
            return null;
        }

        bool isStranger = !friendMemberIds.Contains(room.PeerMemberId);
        return room.IsStranger == isStranger ? null : room with { IsStranger = isStranger };
    }
}
