// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Install.Presentation;

/// <summary>Parses brand hex colors into Win32 GDI <c>COLORREF</c> integers.</summary>
internal static class Win32ColorParser
{
    internal static uint ParseColorRef(string? hex, uint fallbackColorRef)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallbackColorRef;
        }

        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.Length == 7 && span[0] == '#')
        {
            span = span[1..];
        }

        if (span.Length != 6)
        {
            return fallbackColorRef;
        }

        if (!byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
            || !byte.TryParse(span.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
            || !byte.TryParse(span.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return fallbackColorRef;
        }

        return (uint)((b << 16) | (g << 8) | r);
    }
}
