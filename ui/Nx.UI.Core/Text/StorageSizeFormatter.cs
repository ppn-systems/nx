// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.UI.Core.Text;

/// <summary>
/// Formats byte sizes into concise human-readable labels (<c>B</c>, <c>KB</c>, <c>MB</c>, <c>GB</c>).
/// </summary>
public static class StorageSizeFormatter
{
    private const double Kilobyte = 1024.0;
    private const double Megabyte = Kilobyte * 1024.0;
    private const double Gigabyte = Megabyte * 1024.0;

    /// <summary>Formats <paramref name="bytes"/> using binary units.</summary>
    public static string FormatBytes(long bytes)
    {
        long clamped = Math.Max(0, bytes);
        if (clamped < (long)Kilobyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{clamped} B");
        }

        if (clamped < (long)Megabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{clamped / Kilobyte:0.#} KB");
        }

        if (clamped < (long)Gigabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{clamped / Megabyte:0.#} MB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{clamped / Gigabyte:0.#} GB");
    }
}
