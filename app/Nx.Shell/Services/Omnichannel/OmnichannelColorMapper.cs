// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Maps the server tag color (<c>ColorArgb</c>) to the 8-entry UI label palette and back. The values here are the
/// numbers the server stores; <c>Nx.LabelColor0..7</c> in <c>ThemeResources.axaml</c> are what is drawn for them,
/// and some are shaded to stay readable.
/// </summary>
internal static class OmnichannelColorMapper
{
    private static readonly uint[] s_palette =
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

    /// <summary>Returns the opaque ARGB value of a palette index (clamped to 0..7).</summary>
    public static uint ToArgb(byte colorIndex) => s_palette[Math.Min(colorIndex, (byte)(s_palette.Length - 1))];

    /// <summary>Returns the palette index nearest to <paramref name="argb"/> (alpha ignored).</summary>
    public static byte ToIndex(uint argb)
    {
        int r = (int)((argb >> 16) & 0xFF);
        int g = (int)((argb >> 8) & 0xFF);
        int b = (int)(argb & 0xFF);
        byte best = 0;
        long bestDistance = long.MaxValue;
        for (int i = 0; i < s_palette.Length; i++)
        {
            long dr = r - (int)((s_palette[i] >> 16) & 0xFF);
            long dg = g - (int)((s_palette[i] >> 8) & 0xFF);
            long db = b - (int)(s_palette[i] & 0xFF);
            long distance = (dr * dr) + (dg * dg) + (db * db);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = (byte)i;
            }
        }

        return best;
    }
}
