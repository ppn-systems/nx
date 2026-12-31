// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Core.Channels;

/// <summary>Client mirror of the server marker gate; the server stays the authority.</summary>
public static class ThreadMarkerPolicy
{
    /// <summary>True when the platform of the room supports pin, mute and manual-unread markers for this kind of conversation.</summary>
    public static bool Offers(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.Section != WorkspaceSection.Omnichannel || room.ExternalChannel is not ChannelKind kind)
        {
            return false;
        }

        ChannelCapabilities caps = ChannelCapabilitiesTable.For(kind);
        return caps.ThreadMarkers && (!room.IsGroup || caps.Groups);
    }

    /// <summary>True when markers are offered for the room and the caller holds the assign right, or the read right as the account manager.</summary>
    public static bool Allows(ConversationRoomItem room, OmnichannelPermissionSet permissions, bool isAccountManager)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return Offers(room) && (permissions.CanAssign || (permissions.CanRead && isAccountManager));
    }
}
