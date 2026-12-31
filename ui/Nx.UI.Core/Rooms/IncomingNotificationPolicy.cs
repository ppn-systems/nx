// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Core.Rooms;

/// <summary>
/// Decides whether a new incoming message may raise a desktop notification candidate. Mirrors the server
/// notification policy; the server outbox remains authoritative for mobile push.
/// </summary>
public static class IncomingNotificationPolicy
{
    /// <summary>Returns whether <paramref name="message"/> should raise a notification candidate for <paramref name="room"/>.</summary>
    public static bool ShouldNotify(ConversationRoomItem? room, ChatMessageItem message, bool repliesToMyMessage)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.IsDueReminder)
        {
            // The member who made it asked to be told, muted or not; nothing is known of a room the list does not hold.
            return room is not null
                && (message.IsMine
                    || (!IsMuted(room, message) && RoomNotifyLevelDefaults.Resolve(room.Kind, room.NotifyLevel) != NotifyLevel.None));
        }

        if (message.IsSystem)
        {
            return false;
        }

        if (room is null)
        {
            return true;
        }

        bool muted = IsMuted(room, message);
        if (room.Section == WorkspaceSection.Omnichannel)
        {
            // A reply to the customer is news to nobody; a note is written for colleagues.
            return !muted && (message.IsFromCustomer || (message.IsInternalNote && !message.IsMine));
        }

        if (muted)
        {
            return false;
        }

        NotifyLevel level = RoomNotifyLevelDefaults.Resolve(room.Kind, room.NotifyLevel);
        if (level == NotifyLevel.None)
        {
            return message.MentionsMeDirectly;
        }

        if (message.MentionsMe || repliesToMyMessage)
        {
            return true;
        }

        return room.Kind == ConversationKind.Direct || level == NotifyLevel.All;
    }

    private static bool IsMuted(ConversationRoomItem room, ChatMessageItem message)
        => room.MutedUntilUtc is { } until ? until > message.CreatedAtUtc : room.IsMuted;
}
