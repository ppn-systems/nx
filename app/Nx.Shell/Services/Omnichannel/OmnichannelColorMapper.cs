// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Maps the server tag color (<c>ColorArgb</c>) to the 8-entry UI label palette, <see cref="LabelPalette"/>, and back.
/// </summary>
internal static class OmnichannelColorMapper
{
    /// <summary>Returns the opaque ARGB value of a palette index (clamped to 0..7).</summary>
    public static uint ToArgb(byte colorIndex) => LabelPalette.Stored[Math.Min(colorIndex, (byte)(LabelPalette.Stored.Count - 1))];

    /// <summary>Returns the palette index nearest to <paramref name="argb"/> (alpha ignored).</summary>
    public static byte ToIndex(uint argb)
    {
        int r = (int)((argb >> 16) & 0xFF);
        int g = (int)((argb >> 8) & 0xFF);
        int b = (int)(argb & 0xFF);
        byte best = 0;
        long bestDistance = long.MaxValue;
        for (int i = 0; i < LabelPalette.Stored.Count; i++)
        {
            long dr = r - (int)((LabelPalette.Stored[i] >> 16) & 0xFF);
            long dg = g - (int)((LabelPalette.Stored[i] >> 8) & 0xFF);
            long db = b - (int)(LabelPalette.Stored[i] & 0xFF);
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
