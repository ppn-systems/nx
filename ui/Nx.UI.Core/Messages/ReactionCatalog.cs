// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.UI.Core.Messages;

/// <summary>One reaction a user can pick on a message: the contract kind, its glyph and its localized name key.</summary>
/// <param name="Reaction">Contract reaction kind.</param>
/// <param name="Emoji">Glyph shown in the picker and on the chip.</param>
/// <param name="NameKey">Resource key of the localized accessible name.</param>
public sealed record ZaloReactionChoice(Reaction Reaction, string Emoji, string NameKey);

/// <summary>The six reactions of internal chat and Zalo, in contract order; the glyph mapping lives on <c>ReactionPalette</c>.</summary>
public static class ReactionCatalog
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
