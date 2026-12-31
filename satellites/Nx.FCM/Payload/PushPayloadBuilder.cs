// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.Domain.Chat.Messages;

namespace Nx.FCM.Payload;

/// <summary>Builds push messages from outbox entries using ids and fixed localized strings only.</summary>
internal static class PushPayloadBuilder
{
    /// <summary>The only data keys a payload may carry.</summary>
    public static readonly string[] AllowedKeys = ["v", "kind", "organization", "room", "seq", "conversation", "contact", "reason"];

    private const string Title = "Nx";

    /// <summary>Builds the message for <paramref name="entry"/> in the locale of <paramref name="locale"/> (<c>vi-VN</c> default).</summary>
    public static PushMessage Build(NotificationOutboxEntry entry, string? locale)
    {
        ArgumentNullException.ThrowIfNull(entry);

        bool english = locale is not null && locale.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        KeyValuePair<string, string> organization = new("organization", entry.OrganizationId.Value.ToString("D"));
        KeyValuePair<string, string> reason = new("reason", ((int)entry.Reason).ToString(CultureInfo.InvariantCulture));

        KeyValuePair<string, string> version = new("v", "1");

        // An announcement, a customer conversation and a customer without one belong to no chat room.
        KeyValuePair<string, string>[] data = entry.Reason == NotificationReason.Announcement
            ? [version, new("kind", "announcement"), organization, reason]
            : entry.ContactId != Guid.Empty
            ? [version, new("kind", "customer"), organization, new("contact", entry.ContactId.ToString("D")), reason]
            : entry.Reason is NotificationReason.CustomerMessage or NotificationReason.ConversationAssigned or NotificationReason.FollowUpDue
            ? [version, new("kind", "conversation"), organization, new("conversation", entry.ConversationId.ToString("D")), reason]
            :
            [
                version,
                new("kind", "chat"),
                organization,
                new("room", entry.RoomId.Value.ToString("D")),
                new("seq", entry.RoomSeq.ToString(CultureInfo.InvariantCulture)),
                reason,
            ];
        return new PushMessage(Title, english ? EnglishBody(entry.Reason) : VietnameseBody(entry.Reason), data);
    }

    private static string VietnameseBody(NotificationReason reason) => reason switch
    {
        NotificationReason.DirectMessage => "Bạn có tin nhắn mới",
        NotificationReason.DirectMention => "Bạn được nhắc đến",
        NotificationReason.MentionAll => "Có thông báo cho mọi người",
        NotificationReason.QuoteReply => "Có người trả lời tin nhắn của bạn",
        NotificationReason.ChannelMessage => "Có tin nhắn mới trong kênh",
        NotificationReason.Announcement => "Có thông báo quan trọng mới",
        NotificationReason.CustomerMessage => "Khách hàng vừa gửi tin nhắn mới",
        NotificationReason.ConversationAssigned => "Bạn được giao một cuộc trò chuyện với khách hàng",
        NotificationReason.ReminderDue => "Đã đến giờ một lời nhắc",
        NotificationReason.FollowUpDue => "Đã đến giờ chăm sóc khách hàng",
        _ => "Bạn có thông báo mới",
    };

    private static string EnglishBody(NotificationReason reason) => reason switch
    {
        NotificationReason.DirectMessage => "You have a new message",
        NotificationReason.DirectMention => "You were mentioned",
        NotificationReason.MentionAll => "There is an announcement for everyone",
        NotificationReason.QuoteReply => "Someone replied to your message",
        NotificationReason.ChannelMessage => "New message in a channel",
        NotificationReason.Announcement => "There is a new important announcement",
        NotificationReason.CustomerMessage => "A customer sent a new message",
        NotificationReason.ConversationAssigned => "A customer conversation was assigned to you",
        NotificationReason.ReminderDue => "A reminder is due",
        NotificationReason.FollowUpDue => "A customer follow-up is due",
        _ => "You have a new notification",
    };
}
