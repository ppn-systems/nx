// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Channels;

/// <summary>
/// The one explicit client table that names each platform for presentation (badge, logo, display name, reactions). Adding a platform
/// is one new row here beside its <see cref="ChannelCapabilitiesTable"/> row. Explicit registration only: no reflection.
/// </summary>
public static class ChannelPresentationTable
{
    private static readonly ReactionPalette s_zaloReactions = new(ReactionCatalog.Choices);

    private static readonly ChannelPresentation s_zalo = new(
        ChannelKind.ZaloPersonal,
        "Z",
        nameof(LocalizationService.ChannelNameZaloPersonal),
        s_zaloReactions,
        "avares://Nx.UI.Components/Assets/zalo.png",
        "Nx.ZaloBadge",
        HasSquareLogo: true);

    private static readonly ChannelPresentation s_facebook = new(
        ChannelKind.FacebookPage,
        "M",
        nameof(LocalizationService.ChannelNameFacebookPage),
        null,
        "avares://Nx.UI.Components/Assets/facebook.png",
        "Nx.MessengerBadge",
        HasSquareLogo: false);

    private static readonly ChannelPresentation[] s_all = [s_zalo, s_facebook];

    /// <summary>Gets every row.</summary>
    public static IReadOnlyList<ChannelPresentation> All => s_all;

    /// <summary>Gets the six reactions of internal chat (the same instance as the Zalo row's palette).</summary>
    public static ReactionPalette InternalReactions => s_zaloReactions;

    /// <summary>Gets the row of <paramref name="channel"/>; <see langword="null"/> (internal chat) or an undefined kind yields <see cref="ChannelPresentation.Neutral"/>.</summary>
    /// <param name="channel">The channel kind, or <see langword="null"/>.</param>
    /// <returns>The row, never <see langword="null"/>.</returns>
    public static ChannelPresentation For(ChannelKind? channel)
    {
        if (channel is not ChannelKind kind)
        {
            return ChannelPresentation.Neutral;
        }

        for (int i = 0; i < s_all.Length; i++)
        {
            if (s_all[i].Kind == kind)
            {
                return s_all[i];
            }
        }

        return ChannelPresentation.Neutral;
    }

    /// <summary>Gets the row whose badge is <paramref name="badgeText"/>; an empty or unknown text yields <see cref="ChannelPresentation.Neutral"/>.</summary>
    /// <param name="badgeText">The badge text.</param>
    /// <returns>The row, never <see langword="null"/>.</returns>
    public static ChannelPresentation ForBadge(string badgeText)
    {
        for (int i = 0; i < s_all.Length; i++)
        {
            if (string.Equals(s_all[i].BadgeText, badgeText, StringComparison.Ordinal))
            {
                return s_all[i];
            }
        }

        return ChannelPresentation.Neutral;
    }
}
