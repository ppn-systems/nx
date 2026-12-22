// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Channels;

/// <summary>
/// Client capability policy: whether the composer of a conversation may address a participant with an @mention.
/// Reads the compiled capability table; the client never branches on a platform.
/// </summary>
public static class ChannelMentionPolicy
{
    /// <summary>Returns <see langword="true"/> for a group conversation whose channel supports outbound mentions.</summary>
    public static bool Offers(ConversationRoomItem room)
    {
        System.ArgumentNullException.ThrowIfNull(room);
        return room.IsGroup && room.ExternalChannel is ChannelKind kind && ChannelCapabilitiesTable.For(kind).Mentions;
    }
}
