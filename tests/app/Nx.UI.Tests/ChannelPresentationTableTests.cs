// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>The client presentation table: one non-neutral row per platform, neutral for everything else.</summary>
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
    public void Facebook_HasNoReactions()
        => Assert.Null(ChannelPresentationTable.For(ChannelKind.FacebookPage).Reactions);
}
