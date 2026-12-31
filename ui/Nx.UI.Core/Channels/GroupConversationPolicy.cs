// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Channels;

/// <summary>
/// Client mirror of <c>ConversationOutboundPolicy</c> (server). There is deliberately no seen method:
/// the client never sends a seen marker, it only moves its own read cursor, and the Host decides, via
/// <c>ConversationOutboundPolicy</c>, whether a provider seen follows.
/// </summary>
public static class GroupConversationPolicy
{
    /// <summary>Mirrors the server <c>Send</c> action: text, attachment, quote-reply and forward target.</summary>
    public static bool AllowsSend(ConversationRoomItem room)
    {
        System.ArgumentNullException.ThrowIfNull(room);
        return Allows(room);
    }

    /// <summary>Mirrors the server <c>Reaction</c> action.</summary>
    public static bool AllowsReaction(ConversationRoomItem room)
    {
        System.ArgumentNullException.ThrowIfNull(room);
        return Allows(room);
    }

    /// <summary>Mirrors the server <c>Recall</c> action.</summary>
    public static bool AllowsRecall(ConversationRoomItem room)
    {
        System.ArgumentNullException.ThrowIfNull(room);
        return Allows(room);
    }

    /// <summary>
    /// Mirrors the server <c>Poll</c> action: a vote, an end or a create on the platform, in a group of a platform that
    /// has polls. An internal room keeps its own polls.
    /// </summary>
    public static bool AllowsPoll(ConversationRoomItem room)
    {
        System.ArgumentNullException.ThrowIfNull(room);
        if (room.ExternalChannel is not ChannelKind kind)
        {
            return !room.IsGroup;
        }

        ChannelCapabilities capabilities = ChannelCapabilitiesTable.For(kind);
        return room.IsGroup && capabilities.Groups && capabilities.Polls;
    }

    private static bool Allows(ConversationRoomItem room)
    {
        if (!room.IsGroup)
        {
            return true;
        }

        return room.ExternalChannel is ChannelKind kind && ChannelCapabilitiesTable.For(kind).Groups;
    }
}
