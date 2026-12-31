// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>
/// One of the eight colours the chat app offers for a tag. <see cref="Key"/> names the colour in text and in the
/// style sheet; <see cref="Argb"/> is what the server stores.
/// </summary>
public sealed record TagColor(string Key, uint Argb)
{
    /// <summary>Gets the palette, in the app's order.</summary>
    public static IReadOnlyList<TagColor> Palette { get; } =
    [
        new("red", 0xFFE53935),
        new("purple", 0xFF8E24AA),
        new("teal", 0xFF00BFA5),
        new("blue", 0xFF1E88E5),
        new("orange", 0xFFFB8C00),
        new("green", 0xFF43A047),
        new("pink", 0xFFD81B60),
        new("indigo", 0xFF3949AB),
    ];

    /// <summary>Returns the palette entry closest to <paramref name="argb"/> (alpha ignored), as the app shows it.</summary>
    public static TagColor Nearest(uint argb)
    {
        TagColor best = Palette[0];
        long bestDistance = long.MaxValue;
        foreach (TagColor color in Palette)
        {
            long red = (long)((argb >> 16) & 0xFF) - ((color.Argb >> 16) & 0xFF);
            long green = (long)((argb >> 8) & 0xFF) - ((color.Argb >> 8) & 0xFF);
            long blue = (long)(argb & 0xFF) - (color.Argb & 0xFF);
            long distance = (red * red) + (green * green) + (blue * blue);
            if (distance < bestDistance)
            {
                best = color;
                bestDistance = distance;
            }
        }

        return best;
    }
}
