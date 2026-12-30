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

namespace Nx.Contracts.Tests;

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
    }

    [Fact]
    public void Facebook_Row_IsNoRecall_TextCap2000_AccessTokenLinking()
    {
        ChannelCapabilities row = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);

        Assert.Null(row.Recall);
        Assert.Equal(2000, row.MaxTextChars);
        Assert.Equal(AccountLinking.AccessToken, row.Linking);
        Assert.Equal(ExternalAccountIdFormat.Digits, row.ExternalAccountIdFormat);
    }

    [Fact]
    public void OnlyZaloIsConnectedWithoutAnOfficialInterface()
    {
        Assert.True(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).UnofficialInterface);
        Assert.False(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).UnofficialInterface);
        Assert.False(ChannelCapabilities.Unsupported((ChannelKind)99).UnofficialInterface);
    }

    [Fact]
    public void OnlyZaloExpectsSignInsFromOneCountry()
    {
        Assert.Equal("VN", ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).HomeCountry);
        Assert.Equal(string.Empty, ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).HomeCountry);
        Assert.Equal(string.Empty, ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal).HomeCountry);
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

        Assert.Equal(4, rules.Count);
        Assert.All(rules, static r => Assert.Equal(20 * MiB, r.MaxBytes));
        Assert.All(rules, static r => Assert.False(r.AllowsCaption));
        Assert.Null(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).FindAttachment("image/webp"));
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
        ChannelCapabilities row = ChannelCapabilitiesTable.For((ChannelKind)99);

        Assert.Null(row.Recall);
        Assert.Null(row.MaxTextChars);
        Assert.Empty(row.Attachments);
        Assert.Equal(AccountLinking.None, row.Linking);
        Assert.Null(row.FindAttachment("image/png"));
    }

    [Fact]
    public void ReplyWindow_Is24HoursOnFacebookOnly()
    {
        Assert.Equal(TimeSpan.FromHours(24), ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).ReplyWindow);
        Assert.Null(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).ReplyWindow);
        Assert.Null(ChannelCapabilities.Unsupported(ChannelKind.FacebookPage).ReplyWindow);
    }

    [Fact]
    public void Zalo_Row_HasGroups() => Assert.True(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Groups);

    [Fact]
    public void Facebook_Row_HasNoGroups() => Assert.False(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).Groups);

    [Fact]
    public void Unsupported_HasNoGroups() => Assert.False(ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal).Groups);

    [Theory]
    [InlineData(ChannelKind.ZaloPersonal, true)]
    [InlineData(ChannelKind.FacebookPage, false)]
    public void Quotes_AreCarriedByBoth_AndOnlyZaloNamesAMessageByTwoIds(ChannelKind kind, bool needsCliMessageId)
    {
        ChannelCapabilities row = ChannelCapabilitiesTable.For(kind);

        Assert.True(row.Quotes);
        Assert.Equal(needsCliMessageId, row.QuoteNeedsCliMessageId);
    }

    [Fact]
    public void Zalo_Row_HasFriendRequests() => Assert.True(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).FriendRequests);

    [Fact]
    public void Facebook_Row_HasNoFriendRequests() => Assert.False(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).FriendRequests);

    [Fact]
    public void Unsupported_HasNoFriendRequests()
    {
        Assert.False(ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal).FriendRequests);
        Assert.False(ChannelCapabilitiesTable.For((ChannelKind)99).FriendRequests);
    }

    [Fact]
    public void Zalo_Row_HasThreadMarkers() => Assert.True(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).ThreadMarkers);

    [Fact]
    public void Facebook_Row_HasNoThreadMarkers() => Assert.False(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).ThreadMarkers);

    [Fact]
    public void Unsupported_HasNoThreadMarkers()
    {
        Assert.False(ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal).ThreadMarkers);
        Assert.False(ChannelCapabilitiesTable.For((ChannelKind)99).ThreadMarkers);
    }

    [Fact]
    public void ZaloRow_Mentions_IsTrue() => Assert.True(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Mentions);

    [Fact]
    public void FacebookRow_Mentions_IsFalse() => Assert.False(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).Mentions);

    [Fact]
    public void UnsupportedKind_Mentions_IsFalse()
    {
        Assert.False(ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal).Mentions);
        Assert.False(ChannelCapabilitiesTable.For((ChannelKind)99).Mentions);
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

    [Theory]
    [InlineData("image/svg+xml")]
    [InlineData("video/mp4")]
    [InlineData("audio/mpeg")]
    public void Facebook_RejectsSvgVideoAndAudio(string contentType)
        => Assert.Null(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).FindAttachment(contentType));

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
