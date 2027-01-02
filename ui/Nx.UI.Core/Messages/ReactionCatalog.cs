// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Localization;

namespace Nx.UI.Core.Messages;

/// <summary>One reaction a user can pick on a message: the contract kind, its glyph and its localized name key.</summary>
/// <param name="Reaction">Contract reaction kind.</param>
/// <param name="Emoji">Glyph shown in the picker and on the chip.</param>
/// <param name="NameKey">Resource key of the localized accessible name.</param>
public sealed record ReactionChoice(Reaction Reaction, string Emoji, string NameKey);

/// <summary>The six reactions of internal chat and Zalo, in contract order; the glyph mapping lives on <c>ReactionPalette</c>.</summary>
public static class ReactionCatalog
{
    private static readonly ReactionChoice[] s_choices =
    [
        new(Reaction.Like, "\U0001F44D", nameof(LocalizationService.ReactionLikeName)),
        new(Reaction.Heart, "\u2764\uFE0F", nameof(LocalizationService.ReactionHeartName)),
        new(Reaction.Haha, "\U0001F606", nameof(LocalizationService.ReactionHahaName)),
        new(Reaction.Wow, "\U0001F62E", nameof(LocalizationService.ReactionWowName)),
        new(Reaction.Cry, "\U0001F62D", nameof(LocalizationService.ReactionCryName)),
        new(Reaction.Angry, "\U0001F621", nameof(LocalizationService.ReactionAngryName)),
    ];

    /// <summary>Gets the six choices in contract order.</summary>
    public static IReadOnlyList<ReactionChoice> Choices => s_choices;
}
