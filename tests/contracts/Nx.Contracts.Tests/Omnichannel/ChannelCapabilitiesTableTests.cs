// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Xunit;

namespace Nx.Contracts.Tests.Omnichannel;

public sealed class ChannelCapabilitiesTableTests
{
    private const long MiB = 1024L * 1024;

    [Fact]
    public void Zalo_Row_IsRecall24h_NoTextCap_QrLinking()
    {
        ChannelCapabilities row = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal);

        Assert.Equal(TimeSpan.FromHours(24), row.Recall!.Window);
        Assert.Null(row.MaxTextChars);
        Assert.Equal(AccountLinking.QrLogin, row.Linking);
        Assert.Equal(ExternalAccountIdFormat.Any, row.ExternalAccountIdFormat);
        Assert.True(row.Groups && row.FriendRequests && row.ThreadMarkers && row.Mentions);
        Assert.True(row.Quotes && row.QuoteNeedsCliMessageId); // Zalo names a quoted message by two ids.
        Assert.Null(row.ReplyWindow);
        Assert.True(row.UnofficialInterface);
        Assert.Equal("VN", row.HomeCountry); // The only platform that expects sign-ins from one country.
    }

    [Fact]
    public void Facebook_Row_IsNoRecall_TextCap2000_AccessTokenLinking()
    {
        ChannelCapabilities row = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);

        Assert.Null(row.Recall);
        Assert.Equal(2000, row.MaxTextChars);
        Assert.Equal(AccountLinking.AccessToken, row.Linking);
        Assert.Equal(ExternalAccountIdFormat.Digits, row.ExternalAccountIdFormat);
        Assert.False(row.Groups || row.FriendRequests || row.ThreadMarkers || row.Mentions);
        Assert.True(row.Quotes);
        Assert.False(row.QuoteNeedsCliMessageId);
        Assert.Equal(TimeSpan.FromHours(24), row.ReplyWindow);
        Assert.False(row.UnofficialInterface);
        Assert.Equal(string.Empty, row.HomeCountry);
    }

    [Fact]
    public void Zalo_Attachments_AreFiveRulesWithCaptionOnImages()
    {
        IReadOnlyList<ChannelAttachmentRule> rules = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Attachments;

        Assert.Equal(5, rules.Count);
        Assert.All(rules, static r => Assert.Equal(25 * MiB, r.MaxBytes));
        Assert.All(rules.Where(static r => r.ContentType.StartsWith("image/", StringComparison.Ordinal)), static r => Assert.True(r.AllowsCaption));
        Assert.False(rules.Single(static r => r.ContentType == "application/pdf").AllowsCaption);
    }

    [Fact]
    public void Facebook_Attachments_AreFourRulesNoCaption()
    {
        IReadOnlyList<ChannelAttachmentRule> rules = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).Attachments;

        // No SVG, video or audio.
        Assert.Equal(["image/jpeg", "image/png", "image/gif", "application/pdf"], rules.Select(static r => r.ContentType));
        Assert.All(rules, static r => Assert.Equal(20 * MiB, r.MaxBytes));
        Assert.All(rules, static r => Assert.False(r.AllowsCaption));
    }

    [Fact]
    public void EveryDefinedChannelKind_HasExactlyOneRow()
    {
        ChannelKind[] defined = [.. Enum.GetValues<ChannelKind>()];
        ChannelKind[] rows = [.. ChannelCapabilitiesTable.All.Select(static c => c.Kind)];

        Assert.Equal(defined.Order(), rows.Order());
        Assert.Equal(rows.Length, rows.Distinct().Count());
    }

    [Fact]
    public void UndefinedKind_ReturnsUnsupported_WithNoRecallNoRulesAndNoQrLinking()
    {
        foreach (ChannelCapabilities row in new[] { ChannelCapabilitiesTable.For((ChannelKind)99), ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal) })
        {
            Assert.Null(row.Recall);
            Assert.Null(row.MaxTextChars);
            Assert.Empty(row.Attachments);
            Assert.Equal(AccountLinking.None, row.Linking);
            Assert.Null(row.FindAttachment("image/png"));
            Assert.False(row.Groups || row.FriendRequests || row.ThreadMarkers || row.Mentions || row.UnofficialInterface);
            Assert.Null(row.ReplyWindow);
            Assert.Equal(string.Empty, row.HomeCountry);
        }
    }

    [Fact]
    public void Zalo_HistoryPaging_IsGroupOnly()
    {
        ChannelCapabilities zalo = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal);

        Assert.Equal(ChannelHistoryPaging.Group, zalo.HistoryPaging);
        Assert.True(zalo.AcceptsHistoryPaging(ChannelConversationKind.Group));
        Assert.False(zalo.AcceptsHistoryPaging(ChannelConversationKind.Direct));
    }

    [Fact]
    public void Facebook_HistoryPaging_IsNone()
    {
        ChannelCapabilities facebook = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);

        Assert.Equal(ChannelHistoryPaging.None, facebook.HistoryPaging);
        Assert.False(facebook.AcceptsHistoryPaging(ChannelConversationKind.Group));
        Assert.False(facebook.AcceptsHistoryPaging(ChannelConversationKind.Direct));
    }

    [Fact]
    public void AcceptsHistoryPaging_UsesTheKindFlag_AndRejectsAnUndefinedKind()
    {
        ChannelCapabilities both = new(ChannelKind.ZaloPersonal, null, null, [], AccountLinking.None, false, false, false, false, ChannelHistoryPaging.Direct | ChannelHistoryPaging.Group, ExternalAccountIdFormat.Any, false);
        ChannelCapabilities direct = new(ChannelKind.ZaloPersonal, null, null, [], AccountLinking.None, false, false, false, false, ChannelHistoryPaging.Direct, ExternalAccountIdFormat.Any, false);

        Assert.True(both.AcceptsHistoryPaging(ChannelConversationKind.Direct));
        Assert.True(both.AcceptsHistoryPaging(ChannelConversationKind.Group));
        Assert.True(direct.AcceptsHistoryPaging(ChannelConversationKind.Direct));
        Assert.False(direct.AcceptsHistoryPaging(ChannelConversationKind.Group));
        Assert.False(both.AcceptsHistoryPaging((ChannelConversationKind)9));
        Assert.Equal(ChannelHistoryPaging.None, ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal).HistoryPaging);
    }

    [Fact]
    public void FindAttachment_IsCaseInsensitive_AndRejectsNullOrEmpty()
    {
        ChannelCapabilities zalo = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal);
        ChannelCapabilities facebook = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);

        Assert.NotNull(zalo.FindAttachment("IMAGE/PNG"));
        Assert.NotNull(facebook.FindAttachment("Application/PDF"));
        Assert.Null(zalo.FindAttachment(null));
        Assert.Null(facebook.FindAttachment(string.Empty));
    }

    [Fact]
    public void Constructor_RejectsDuplicateContentTypesNonPositiveCapAndNonPositiveRecallWindow()
    {
        ChannelAttachmentRule[] duplicates = [new("image/png", 1, true), new("IMAGE/PNG", 2, false)];

        _ = Assert.Throws<ArgumentException>(() => new ChannelCapabilities(ChannelKind.ZaloPersonal, null, null, duplicates, AccountLinking.None, false, false, false, false, ChannelHistoryPaging.None, ExternalAccountIdFormat.Any, false));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ChannelCapabilities(ChannelKind.ZaloPersonal, null, 0, [], AccountLinking.None, false, false, false, false, ChannelHistoryPaging.None, ExternalAccountIdFormat.Any, false));
        _ = Assert.Throws<ArgumentNullException>(() => new ChannelCapabilities(ChannelKind.ZaloPersonal, null, null, null!, AccountLinking.None, false, false, false, false, ChannelHistoryPaging.None, ExternalAccountIdFormat.Any, false));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new RecallCapability(TimeSpan.Zero));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new RecallCapability(TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void Capabilities_AreImmutable()
    {
        foreach (Type type in new[] { typeof(ChannelCapabilities), typeof(RecallCapability) })
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                MethodInfo? setter = property.SetMethod;
                Assert.True(
                    setter is null || setter.ReturnParameter.GetRequiredCustomModifiers().Any(static m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit"),
                    $"{type.Name}.{property.Name} must not have a public setter.");
            }
        }
    }
}
