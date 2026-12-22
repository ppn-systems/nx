// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;

namespace Nx.UI.Core.Channels;

/// <summary>How the client shows one channel platform: the facts the contracts capability table does not describe.</summary>
/// <param name="Kind">The platform.</param>
/// <param name="BadgeText">One or two letters shown on the conversation badge.</param>
/// <param name="NameKey">Resource key of the localized display name.</param>
/// <param name="Reactions">The reactions an agent can send, or <see langword="null"/> when the platform has none.</param>
/// <param name="LogoAsset">Asset URI of the platform logo, or empty when there is none.</param>
/// <param name="BadgeBrushKey">Theme resource key of the badge brush, or empty when there is none.</param>
/// <param name="HasSquareLogo">Whether the logo is a square that needs rounded corners; otherwise it is shown as drawn.</param>
public sealed record ChannelPresentation(
    ChannelKind Kind,
    string BadgeText,
    string NameKey,
    ReactionPalette? Reactions,
    string LogoAsset,
    string BadgeBrushKey,
    bool HasSquareLogo)
{
    /// <summary>Gets the presentation of internal chat and of an undefined kind: no badge, no name, no reactions, no logo.</summary>
    public static ChannelPresentation Neutral { get; } = new(default, string.Empty, string.Empty, null, string.Empty, string.Empty, false);
}
