// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Pure domain notification routing policy deciding whether a committed message triggers a notification outbox row.
/// </summary>
public static class NotificationPolicy
{
    /// <summary>
    /// Evaluates the <see cref="NotificationReason"/> for a recipient, or <see langword="null"/> if suppressed.
    /// </summary>
    public static NotificationReason? EvaluateReason(
        RoomKind roomKind,
        RoomMemberRecord recipient,
        bool isDirectMention,
        bool isMentionAll,
        bool isQuoteReply)
    {
        ArgumentNullException.ThrowIfNull(recipient);

        NotifyLevel effectiveLevel = recipient.NotifyLevel == NotifyLevel.Default
            ? (roomKind is RoomKind.Direct or RoomKind.PrivateChannel ? NotifyLevel.All : NotifyLevel.Mentions)
            : recipient.NotifyLevel;

        if (effectiveLevel == NotifyLevel.None)
        {
            return isDirectMention ? NotificationReason.DirectMention : null;
        }

        if (isDirectMention)
        {
            return NotificationReason.DirectMention;
        }

        if (isQuoteReply)
        {
            return NotificationReason.QuoteReply;
        }

        if (isMentionAll)
        {
            return NotificationReason.MentionAll;
        }

        if (roomKind == RoomKind.Direct)
        {
            return NotificationReason.DirectMessage;
        }

        return effectiveLevel == NotifyLevel.All ? NotificationReason.ChannelMessage : null;
    }
}
