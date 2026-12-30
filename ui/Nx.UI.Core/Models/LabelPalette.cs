// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.UI.Core.Models;

/// <summary>
/// The eight colours a member can give a tag or a step: the numbers the server stores. <c>Nx.LabelColor0..7</c> of the
/// theme are what is drawn for a tag, and some are shaded to stay readable.
/// </summary>
public static class LabelPalette
{
    /// <summary>The colours, in the order of the theme's keys.</summary>
    public static IReadOnlyList<uint> Stored { get; } =
    [
        0xFFE53935,
        0xFF8E24AA,
        0xFF00BFA5,
        0xFF1E88E5,
        0xFFFB8C00,
        0xFF43A047,
        0xFFD81B60,
        0xFF3949AB,
    ];
}
