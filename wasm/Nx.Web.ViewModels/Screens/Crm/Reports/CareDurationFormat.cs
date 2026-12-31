// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Web.ViewModels.Screens.Crm.Reports;

/// <summary>A waiting time in words, with the unit texts of the page language.</summary>
public static class CareDurationFormat
{
    /// <summary>
    /// Formats <paramref name="duration"/> as seconds, minutes, or hours and minutes. <paramref name="text"/> resolves
    /// <c>Stats_Seconds</c>, <c>Stats_Minutes</c> and <c>Stats_Hours</c>.
    /// </summary>
    public static string Format(TimeSpan duration, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (duration < TimeSpan.FromMinutes(1))
        {
            return string.Format(CultureInfo.CurrentCulture, text("Stats_Seconds"), (int)duration.TotalSeconds);
        }

        return duration < TimeSpan.FromHours(1)
            ? string.Format(CultureInfo.CurrentCulture, text("Stats_Minutes"), (int)duration.TotalMinutes)
            : string.Format(CultureInfo.CurrentCulture, text("Stats_Hours"), (int)duration.TotalHours, duration.Minutes);
    }
}
