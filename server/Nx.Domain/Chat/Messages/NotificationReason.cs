// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Rooms;

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Coarse push notification trigger reason stored in <c>notification_outbox</c> (no message text).
/// </summary>
public enum NotificationReason : short
{
    /// <summary>New message in a 1-1 direct message room.</summary>
    DirectMessage = 1,

    /// <summary>Member was directly mentioned (<c>@user</c>).</summary>
    DirectMention = 2,

    /// <summary>Channel-wide <c>@all</c> mention.</summary>
    MentionAll = 3,

    /// <summary>Inline quote-reply to the member's message.</summary>
    QuoteReply = 4,

    /// <summary>New message in a channel with <see cref="NotifyLevel.All"/>.</summary>
    ChannelMessage = 5,

    /// <summary>An important announcement to everybody in the organization started.</summary>
    Announcement = 6,

    /// <summary>A customer wrote in a conversation that is assigned to the member.</summary>
    CustomerMessage = 7,

    /// <summary>The member was added to the assignees of a customer conversation by somebody else or by the system.</summary>
    ConversationAssigned = 8,

    /// <summary>The time of a reminder on the board of a room the member is in came.</summary>
    ReminderDue = 9,

    /// <summary>The time of a follow-up of the member about a customer came.</summary>
    FollowUpDue = 10,
}
