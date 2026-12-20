// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.UI.Core.Models;

/// <summary>One reaction an agent can pick on a Zalo message: the contract kind, its glyph and its localized name key.</summary>
/// <param name="Reaction">Contract reaction kind.</param>
/// <param name="Emoji">Glyph shown in the picker and on the chip.</param>
/// <param name="NameKey">Resource key of the localized accessible name.</param>
public sealed record ZaloReactionChoice(Reaction Reaction, string Emoji, string NameKey);

/// <summary>The six reactions Zalo offers, in contract order; the glyph mapping lives on <c>ReactionPalette</c>.</summary>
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
}
