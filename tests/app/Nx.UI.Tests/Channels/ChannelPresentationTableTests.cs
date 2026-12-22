// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Channels;

/// <summary>The client presentation table: one non-neutral row per platform, neutral for everything else.</summary>
[Collection("Headless")]
public sealed class ChannelPresentationTableTests
{
    [Fact]
    public void EveryChannelKind_HasANonNeutralRow_WithBadgeAndNameKey()
    {
        LocalizationService loc = new();
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            ChannelPresentation row = ChannelPresentationTable.For(kind);

            Assert.Equal(kind, row.Kind);
            Assert.NotEqual(string.Empty, row.BadgeText);
            Assert.NotEqual(string.Empty, row.NameKey);
            foreach (AppLocale locale in Enum.GetValues<AppLocale>())
            {
                loc.Locale = locale;
                Assert.NotEqual(row.NameKey, loc.Get(row.NameKey));
            }
        }
    }

    [Fact]
    public void UndefinedKind_IsNeutral_NeverZalo()
    {
        Assert.Equal(ChannelPresentation.Neutral, ChannelPresentationTable.For((ChannelKind)99));
        Assert.Equal(ChannelPresentation.Neutral, ChannelPresentationTable.For(null));
        Assert.Equal(string.Empty, ChannelPresentation.Neutral.BadgeText);
        Assert.Null(ChannelPresentation.Neutral.Reactions);
    }

    [Fact]
    public void ReactionPalette_RoundTripsEveryChoice()
    {
        ReactionPalette palette = ChannelPresentationTable.InternalReactions;

        Assert.Same(ChannelPresentationTable.For(ChannelKind.ZaloPersonal).Reactions, palette);
        foreach (Nx.UI.Core.Models.ZaloReactionChoice choice in palette.Choices)
        {
            Assert.Equal(choice.Emoji, palette.EmojiOf(choice.Reaction));
            Assert.True(palette.TryFromEmoji(choice.Emoji, out Reaction back));
            Assert.Equal(choice.Reaction, back);
        }

        Assert.Equal(string.Empty, palette.EmojiOf(Reaction.None));
        Assert.False(palette.TryFromEmoji("x", out _));
    }

    [Fact]
    public void BadgeTexts_AreUnique_AndForBadgeFindsEachRow()
    {
        Assert.Equal(ChannelPresentationTable.All.Count, ChannelPresentationTable.All.Select(static r => r.BadgeText).Distinct(StringComparer.Ordinal).Count());
        Assert.All(ChannelPresentationTable.All, static r => Assert.Same(r, ChannelPresentationTable.ForBadge(r.BadgeText)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("F")]
    [InlineData("z")]
    public void ForBadge_UnknownText_IsNeutral(string badgeText)
        => Assert.Same(ChannelPresentation.Neutral, ChannelPresentationTable.ForBadge(badgeText));

    [Fact]
    public async Task EveryRow_HasAnExistingLogoAsset_AndBrushKey()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                Uri themes = new("avares://Nx.UI.Components/Themes/ThemeResources.axaml");
                ResourceDictionary resources = (ResourceDictionary)AvaloniaXamlLoader.Load(themes);
                Assert.All(
                    ChannelPresentationTable.All,
                    row =>
                    {
                        Assert.True(AssetLoader.Exists(new Uri(row.LogoAsset)), row.LogoAsset);
                        foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                        {
                            Assert.True(resources.TryGetResource(row.BadgeBrushKey, theme, out object? brush), row.BadgeBrushKey);
                            _ = Assert.IsType<IBrush>(brush, exactMatch: false);
                        }
                    });
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public void Facebook_HasNoReactions()
        => Assert.Null(ChannelPresentationTable.For(ChannelKind.FacebookPage).Reactions);
}
