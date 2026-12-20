// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Channels;

/// <summary>
/// The one explicit client table that names each platform for presentation (badge, display name, reactions). Adding a platform
/// is one new row here beside its <see cref="ChannelCapabilitiesTable"/> row. Explicit registration only: no reflection.
/// </summary>
public static class ChannelPresentationTable
{
    private static readonly ReactionPalette s_zaloReactions = new(ZaloReactionCatalog.Choices);

    private static readonly ChannelPresentation s_zalo = new(ChannelKind.ZaloPersonal, "Z", "ChannelNameZaloPersonal", s_zaloReactions);

    private static readonly ChannelPresentation s_facebook = new(ChannelKind.FacebookPage, "M", "ChannelNameFacebookPage", null);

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
}
