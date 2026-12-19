// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.UI.Core.Models;

/// <summary>One reaction an agent can pick on a Zalo message: the contract kind, its glyph and its localized name key.</summary>
/// <param name="Reaction">Contract reaction kind.</param>
/// <param name="Emoji">Glyph shown in the picker and on the chip.</param>
/// <param name="NameKey">Resource key of the localized accessible name.</param>
public sealed record ZaloReactionChoice(Reaction Reaction, string Emoji, string NameKey);

/// <summary>The six reactions Zalo offers, in contract order, and the emoji mapping used by chips and the picker.</summary>
public static class ZaloReactionCatalog
{
    private static readonly ZaloReactionChoice[] s_choices =
    [
        new(Reaction.Like, "\U0001F44D", "ReactionLikeName"),
        new(Reaction.Heart, "\u2764\uFE0F", "ReactionHeartName"),
        new(Reaction.Haha, "\U0001F606", "ReactionHahaName"),
        new(Reaction.Wow, "\U0001F62E", "ReactionWowName"),
        new(Reaction.Cry, "\U0001F62D", "ReactionCryName"),
        new(Reaction.Angry, "\U0001F621", "ReactionAngryName"),
    ];

    /// <summary>Gets the six choices in contract order.</summary>
    public static IReadOnlyList<ZaloReactionChoice> Choices => s_choices;

    /// <summary>Returns the glyph of a reaction, or an empty string for <see cref="Reaction.None"/> and undefined values.</summary>
    public static string EmojiOf(Reaction reaction)
    {
        for (int i = 0; i < s_choices.Length; i++)
        {
            if (s_choices[i].Reaction == reaction)
            {
                return s_choices[i].Emoji;
            }
        }

        return string.Empty;
    }

    /// <summary>Resolves a glyph (ordinal compare) back to its reaction kind.</summary>
    public static bool TryFromEmoji(string? emoji, out Reaction reaction)
    {
        for (int i = 0; i < s_choices.Length; i++)
        {
            if (string.Equals(s_choices[i].Emoji, emoji, StringComparison.Ordinal))
            {
                reaction = s_choices[i].Reaction;
                return true;
            }
        }

        reaction = Reaction.None;
        return false;
    }
}
