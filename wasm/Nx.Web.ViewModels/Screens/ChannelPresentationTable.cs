// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Display data of one channel platform in the admin portal (resource keys only, never capability facts).</summary>
/// <param name="Kind">The platform.</param>
/// <param name="KindLabelKey">The resource key of the human-readable platform label.</param>
public sealed record ChannelPresentation(ChannelKind Kind, string KindLabelKey);

/// <summary>
/// The one explicit table of portal display data per platform. This table and nothing else in <c>wasm/</c> names a
/// <see cref="ChannelKind"/> member; behaviour differences come from <see cref="ChannelCapabilitiesTable"/>.
/// </summary>
public static class ChannelPresentationTable
{
    private static readonly ChannelPresentation s_zalo = new(ChannelKind.ZaloPersonal, "Channels_Kind_Zalo");
    private static readonly ChannelPresentation s_facebook = new(ChannelKind.FacebookPage, "Channels_Kind_Messenger");
    private static readonly ChannelPresentation[] s_all = [s_zalo, s_facebook];

    /// <summary>Gets every registered platform row.</summary>
    public static IReadOnlyList<ChannelPresentation> All => s_all;

    /// <summary>Gets the neutral row returned for a kind with no registered row.</summary>
    public static ChannelPresentation Unknown { get; } = new(default, "Channels_Kind_Unknown");

    /// <summary>Returns the row of <paramref name="kind"/>, or <see cref="Unknown"/> when none is registered.</summary>
    /// <param name="kind">The platform.</param>
    public static ChannelPresentation For(ChannelKind kind)
    {
        for (int i = 0; i < s_all.Length; i++)
        {
            if (s_all[i].Kind == kind)
            {
                return s_all[i];
            }
        }

        return Unknown;
    }
}
