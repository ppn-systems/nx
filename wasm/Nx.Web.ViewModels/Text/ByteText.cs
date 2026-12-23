// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Web.ViewModels.Text;

/// <summary>Byte counts as an administrator reads them; 1 KB is 1,024 bytes.</summary>
public static class ByteText
{
    /// <summary>One gigabyte in bytes.</summary>
    public const long Gigabyte = 1L << 30;

    private static readonly string[] s_units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>Formats <paramref name="bytes"/> in the current culture with at most one decimal.</summary>
    public static string Format(long bytes)
    {
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < s_units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Create(CultureInfo.CurrentCulture, $"{Math.Round(value, 1):#,0.#} {s_units[unit]}");
    }
}
