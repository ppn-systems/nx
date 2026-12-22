// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Web.ViewModels.Text;

/// <summary>
/// Formats Unix-millisecond timestamps in the browser's time zone.
/// </summary>
public static class TimeText
{
    /// <summary>Formats <paramref name="unixMs"/> as <c>dd/MM/yyyy HH:mm</c>, or an em dash when it is not set.</summary>
    public static string Format(long unixMs, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return unixMs <= 0
            ? "—"
            : TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(unixMs), zone)
                .ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    }
}
