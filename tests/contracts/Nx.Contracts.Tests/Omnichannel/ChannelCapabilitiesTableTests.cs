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
    public void Zalo_Attachments_AreTenRulesWithCaptionOnImages()
    {
        IReadOnlyList<ChannelAttachmentRule> rules = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Attachments;

        Assert.Equal(10, rules.Count);
        Assert.All(rules, static r => Assert.Equal(25 * MiB, r.MaxBytes));
        Assert.All(rules.Where(static r => r.ContentType.StartsWith("image/", StringComparison.Ordinal)), static r => Assert.True(r.AllowsCaption));
        Assert.All(rules.Where(static r => !r.ContentType.StartsWith("image/", StringComparison.Ordinal)), static r => Assert.False(r.AllowsCaption));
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

    public static TheoryData<ChannelKind> Platforms => new(Enum.GetValues<ChannelKind>());

    // Every member of a row, so that one forgotten (which then means "not supported" or "no limit") shows here.
    [Theory]
    [MemberData(nameof(Platforms))]
    public void Row_IsPinnedMemberByMember(ChannelKind kind)
    {
        ChannelCapabilities expected = kind switch
        {
            ChannelKind.ZaloPersonal => new()
            {
                Kind = ChannelKind.ZaloPersonal,
                Recall = new RecallCapability(TimeSpan.FromHours(24)),
                MaxTextChars = null,
                Attachments =
                [
                    new ChannelAttachmentRule("image/jpeg", 25 * MiB, true),
                    new ChannelAttachmentRule("image/png", 25 * MiB, true),
                    new ChannelAttachmentRule("image/gif", 25 * MiB, true),
                    new ChannelAttachmentRule("image/webp", 25 * MiB, true),
                    new ChannelAttachmentRule("application/pdf", 25 * MiB, false),
                    new ChannelAttachmentRule("audio/aac", 25 * MiB, false),
                    new ChannelAttachmentRule("audio/mp4", 25 * MiB, false),
                    new ChannelAttachmentRule("audio/mpeg", 25 * MiB, false),
                    new ChannelAttachmentRule("audio/ogg", 25 * MiB, false),
                    new ChannelAttachmentRule("audio/wav", 25 * MiB, false),
                ],
                Linking = AccountLinking.QrLogin,
                Groups = true,
                FriendRequests = true,
                ThreadMarkers = true,
                Mentions = true,
                HistoryPaging = ChannelHistoryPaging.Group,
                ExternalAccountIdFormat = ExternalAccountIdFormat.Any,
                UnofficialInterface = true,
                ReplyWindow = null,
                EgressProxy = true,
                Quotes = true,
                QuoteNeedsCliMessageId = true,
                HomeCountry = "VN",
                Polls = true,
                ReceivedFriendRequests = true,
                AccountProfileManagement = true,
                ProviderLabels = true,
                ProviderQuickMessages = true,
                OriginalPhoto = true,
                RichVideoAndLinks = true,
                StickersAndGifs = true,
                GroupManagement = true,
                GroupBoard = true,
                PollManagement = true,
                ConversationTools = true,
                MessagePinsAndReceipts = true,
                FriendDirectory = true,
                VoipCalling = true,
                CataloguesAndProducts = true,
                RemindersAndAutoReply = true,
            },
            ChannelKind.FacebookPage => new()
            {
                Kind = ChannelKind.FacebookPage,
                Recall = null,
                MaxTextChars = 2000,
                Attachments =
                [
                    new ChannelAttachmentRule("image/jpeg", 20 * MiB, false),
                    new ChannelAttachmentRule("image/png", 20 * MiB, false),
                    new ChannelAttachmentRule("image/gif", 20 * MiB, false),
                    new ChannelAttachmentRule("application/pdf", 20 * MiB, false),
                ],
                Linking = AccountLinking.AccessToken,
                Groups = false,
                FriendRequests = false,
                ThreadMarkers = false,
                Mentions = false,
                HistoryPaging = ChannelHistoryPaging.None,
                ExternalAccountIdFormat = ExternalAccountIdFormat.Digits,
                UnofficialInterface = false,
                ReplyWindow = TimeSpan.FromHours(24),
                EgressProxy = false,
                Quotes = true,
                QuoteNeedsCliMessageId = false,
                HomeCountry = string.Empty,
                Polls = false,
                ReceivedFriendRequests = false,
            },
            _ => throw new InvalidOperationException($"No pinned row for {kind}."),
        };

        ChannelCapabilities row = ChannelCapabilitiesTable.For(kind);

        // Assert.Equal on the two records would compare Kind alone, their equality, so each property is compared.
        Assert.All(
            typeof(ChannelCapabilities).GetProperties(BindingFlags.Public | BindingFlags.Instance),
            property => Assert.Equal(property.GetValue(expected), property.GetValue(row)));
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
        ChannelCapabilities both = new() { Kind = ChannelKind.ZaloPersonal, Linking = AccountLinking.None, HistoryPaging = ChannelHistoryPaging.Direct | ChannelHistoryPaging.Group };
        ChannelCapabilities direct = new() { Kind = ChannelKind.ZaloPersonal, Linking = AccountLinking.None, HistoryPaging = ChannelHistoryPaging.Direct };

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
    public void Initializers_RejectDuplicateContentTypesNonPositiveCapAndNonPositiveWindows()
    {
        ChannelAttachmentRule[] duplicates = [new("image/png", 1, true), new("IMAGE/PNG", 2, false)];

        _ = Assert.Throws<ArgumentException>(() => new ChannelCapabilities { Kind = ChannelKind.ZaloPersonal, Linking = AccountLinking.None, Attachments = duplicates });
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ChannelCapabilities { Kind = ChannelKind.ZaloPersonal, Linking = AccountLinking.None, MaxTextChars = 0 });
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ChannelCapabilities { Kind = ChannelKind.ZaloPersonal, Linking = AccountLinking.None, ReplyWindow = TimeSpan.Zero });
        _ = Assert.Throws<ArgumentNullException>(() => new ChannelCapabilities { Kind = ChannelKind.ZaloPersonal, Linking = AccountLinking.None, HomeCountry = null! });
        _ = Assert.Throws<ArgumentNullException>(() => new ChannelCapabilities { Kind = ChannelKind.ZaloPersonal, Linking = AccountLinking.None, Attachments = null! });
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
