// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nx.UI.Core.Localization;

namespace Nx.UI.Core.Text;

/// <summary>
/// Locale-aware short, clock, and date-separator timestamp formatter backed by <see cref="LocalizationService"/>.
/// </summary>
public static class RelativeTimeFormatter
{
    /// <summary>Formats a compact timestamp for the conversation list sidebar.</summary>
    public static string FormatShort(DateTimeOffset timestampUtc, DateTimeOffset nowUtc, LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);

        DateTimeOffset local = timestampUtc.ToLocalTime();
        DateTimeOffset localNow = nowUtc.ToLocalTime();
        TimeSpan elapsed = localNow - local;

        if (elapsed.TotalMinutes < 1)
        {
            return localization.TimeJustNow;
        }

        if (elapsed.TotalMinutes < 60 && local.Date == localNow.Date)
        {
            int minutes = Math.Max(1, (int)elapsed.TotalMinutes);
            return localization.Format(nameof(LocalizationService.TimeMinutesAgoFormat), minutes);
        }

        if (local.Date == localNow.Date)
        {
            return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        if (local.Date == localNow.Date.AddDays(-1))
        {
            return localization.TimeYesterday;
        }

        string pattern = localization.TimeShortDatePattern;
        return local.ToString(pattern, localization.ActiveCulture);
    }

    /// <summary>Formats a date-separator pill inside the message timeline.</summary>
    public static string FormatDateHeader(DateTimeOffset timestampUtc, DateTimeOffset nowUtc, LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);

        DateTimeOffset local = timestampUtc.ToLocalTime();
        DateTimeOffset localNow = nowUtc.ToLocalTime();
        string monthDayPattern = localization.DateMonthDayPattern;
        string monthDay = local.ToString(monthDayPattern, localization.ActiveCulture);

        if (local.Date == localNow.Date)
        {
            return localization.Format(nameof(LocalizationService.DateTodayFormat), monthDay);
        }

        if (local.Date == localNow.Date.AddDays(-1))
        {
            return localization.Format(nameof(LocalizationService.DateYesterdayFormat), monthDay);
        }

        string fullPattern = localization.DateFullPattern;
        return local.ToString(fullPattern, localization.ActiveCulture);
    }

    /// <summary>Formats a compact <c>HH:mm</c> clock string for message bubbles.</summary>
    public static string FormatClock(DateTimeOffset timestampUtc)
        => timestampUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
}
