// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nx.Domain.Chat.Messages;
using Nx.FCM.Payload;
using Xunit;

namespace Nx.FCM.Tests;

/// <summary>Mention pushes carry ids, a numeric reason and fixed strings only (PDP Law 91/2025: no message text, names or room titles).</summary>
public sealed class MentionPushPayloadTests
{
    private static readonly NotificationReason[] s_mentionReasons = [NotificationReason.DirectMention, NotificationReason.MentionAll, NotificationReason.QuoteReply];

    private static readonly (string Locale, string Direct, string All)[] s_fixedStrings =
    [
        ("vi-VN", "Bạn được nhắc đến", "Có thông báo cho mọi người"),
        ("en-US", "You were mentioned", "There is an announcement for everyone"),
    ];

    [Fact]
    public void PayloadBuilder_MentionReasons_UseFixedStringsAndNeverContainRoomOrMemberText()
    {
        foreach ((string locale, string direct, string all) in s_fixedStrings)
        {
            PushMessage directMessage = PushPayloadBuilder.Build(Samples.Entry(NotificationReason.DirectMention), locale);
            PushMessage allMessage = PushPayloadBuilder.Build(Samples.Entry(NotificationReason.MentionAll), locale);
            Assert.Equal("Nx", directMessage.Title);
            Assert.Equal(direct, directMessage.Body);
            Assert.Equal("Nx", allMessage.Title);
            Assert.Equal(all, allMessage.Body);
        }

        foreach (NotificationReason reason in s_mentionReasons)
        {
            NotificationOutboxEntry entry = Samples.Entry(reason);
            string[] forbidden =
            [
                entry.OrganizationId.Value.ToString("D"),
                entry.RoomId.Value.ToString("D"),
                entry.MemberId.Value.ToString("D"),
                entry.RoomSeq.ToString(CultureInfo.InvariantCulture),
            ];
            foreach (string locale in new[] { "vi-VN", "en-US", string.Empty })
            {
                PushMessage message = PushPayloadBuilder.Build(entry, locale);
                foreach (string value in forbidden)
                {
                    Assert.DoesNotContain(value, message.Title, StringComparison.Ordinal);
                    Assert.DoesNotContain(value, message.Body, StringComparison.Ordinal);
                }
            }
        }
    }

    [Theory]
    [InlineData("vi-VN", "Đã đến giờ một lời nhắc")]
    [InlineData("en-US", "A reminder is due")]
    public void PayloadBuilder_DueReminder_CarriesTheChatKeysAndFixedText(string locale, string body)
    {
        NotificationOutboxEntry entry = Samples.Entry(NotificationReason.ReminderDue);

        PushMessage message = PushPayloadBuilder.Build(entry, locale);

        Assert.Equal("Nx", message.Title);
        Assert.Equal(body, message.Body);
        Assert.Equal(["v", "kind", "organization", "room", "seq", "reason"], message.Data.Select(static p => p.Key));
        Assert.Equal(
            ["1", "chat", entry.OrganizationId.Value.ToString("D"), entry.RoomId.Value.ToString("D"), entry.RoomSeq.ToString(CultureInfo.InvariantCulture), "9"],
            message.Data.Select(static p => p.Value));
    }

    [Theory]
    [InlineData(NotificationReason.CustomerMessage, "vi-VN", "Khách hàng vừa gửi tin nhắn mới")]
    [InlineData(NotificationReason.CustomerMessage, "en-US", "A customer sent a new message")]
    [InlineData(NotificationReason.ConversationAssigned, "vi-VN", "Bạn được giao một cuộc trò chuyện với khách hàng")]
    [InlineData(NotificationReason.ConversationAssigned, "en-US", "A customer conversation was assigned to you")]
    public void PayloadBuilder_CustomerReasons_CarryTheConversationIdAndFixedText(NotificationReason reason, string locale, string body)
    {
        NotificationOutboxEntry entry = Samples.Entry(reason);

        PushMessage message = PushPayloadBuilder.Build(entry, locale);

        Assert.Equal(["v", "kind", "organization", "conversation", "reason"], message.Data.Select(static p => p.Key));
        Assert.Equal(
            ["1", "conversation", entry.OrganizationId.Value.ToString("D"), entry.ConversationId.ToString("D"), ((int)reason).ToString(CultureInfo.InvariantCulture)],
            message.Data.Select(static p => p.Value));
        Assert.Equal("Nx", message.Title);
        Assert.Equal(body, message.Body);
    }

    [Fact]
    public void PayloadBuilder_MentionReasons_CarryOnlyAllowedKeysWithGuidAndNumericValues()
    {
        foreach (NotificationReason reason in s_mentionReasons)
        {
            foreach (string locale in new[] { "vi-VN", "en-US" })
            {
                PushMessage message = PushPayloadBuilder.Build(Samples.Entry(reason), locale);
                Dictionary<string, string> data = message.Data.ToDictionary(static p => p.Key, static p => p.Value);

                Assert.Equal(PushPayloadBuilder.AllowedKeys.Where(static k => k is not ("conversation" or "contact")), message.Data.Select(static p => p.Key));
                Assert.True(Guid.TryParseExact(data["organization"], "D", out _));
                Assert.True(Guid.TryParseExact(data["room"], "D", out _));
                Assert.True(long.TryParse(data["seq"], NumberStyles.None, CultureInfo.InvariantCulture, out _));
                Assert.True(int.TryParse(data["reason"], NumberStyles.None, CultureInfo.InvariantCulture, out _));
                Assert.True(int.TryParse(data["v"], NumberStyles.None, CultureInfo.InvariantCulture, out _));
                Assert.Equal("chat", data["kind"]);
            }
        }
    }
}
