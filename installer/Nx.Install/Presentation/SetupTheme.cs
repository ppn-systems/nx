// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Install.Presentation;

/// <summary>The window's colours as Win32 <c>COLORREF</c> values, <c>0x00BBGGRR</c>, from the brand and Windows' light or dark mode.</summary>
internal sealed record SetupTheme(
    bool IsDark,
    uint Accent,
    uint AccentInk,
    uint Surface,
    uint Card,
    uint Border,
    uint Footer,
    uint Ink,
    uint MutedInk,
    uint Danger)
{
    private const uint White = 0x00FFFFFF;

    internal static SetupTheme Create(bool dark, string brandColorHex)
    {
        uint accent = Parse(brandColorHex);

        // A brand colour as dark as the dark surface, or as light as the light one, would not be seen.
        if (dark && Luminance(accent) < 90)
        {
            accent = Blend(accent, White, 0.4);
        }
        else if (!dark && Luminance(accent) > 200)
        {
            accent = Blend(accent, 0, 0.4);
        }

        uint accentInk = Luminance(accent) >= 145 ? 0x00141414u : White;
        return dark
            ? new SetupTheme(true, accent, accentInk, 0x00202020, 0x002B2B2B, 0x00555555, 0x00191919, White, 0x00C2C2C2, 0x007070FF)
            : new SetupTheme(false, accent, accentInk, 0x00F9F9F9, White, 0x00B8B8B8, 0x00EBEBEB, 0x001A1A1A, 0x005C5C5C, 0x001C1CC4);
    }

    internal static uint Blend(uint from, uint to, double amount)
    {
        uint Channel(int shift) => (uint)Math.Round(((from >> shift) & 0xFF) + ((((to >> shift) & 0xFF) - (double)((from >> shift) & 0xFF)) * amount));
        return Channel(0) | (Channel(8) << 8) | (Channel(16) << 16);
    }

    private static uint Parse(string hex) =>
        hex is ['#', ..] && hex.Length == 7 && uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb)
            ? ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | (rgb >> 16)
            : 0x00D47800;

    private static uint Luminance(uint bgr) => ((299 * (bgr & 0xFF)) + (587 * ((bgr >> 8) & 0xFF)) + (114 * (bgr >> 16))) / 1000;
}
