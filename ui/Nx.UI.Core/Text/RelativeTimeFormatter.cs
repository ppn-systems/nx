// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using Nx.UI.Core.Platform;

namespace Nx.UI.Core.Text;

/// <summary>
/// Locale-aware short, clock, and date-separator timestamp formatter.
/// </summary>
public static class RelativeTimeFormatter
{
    /// <summary>Formats a compact timestamp for the conversation list sidebar.</summary>
    public static string FormatShort(DateTimeOffset timestampUtc, DateTimeOffset nowUtc, AppLocale locale)
    {
        DateTimeOffset local = timestampUtc.ToLocalTime();
        DateTimeOffset localNow = nowUtc.ToLocalTime();
        TimeSpan elapsed = localNow - local;

        if (elapsed.TotalMinutes < 1)
        {
            return locale == AppLocale.Vietnamese ? "Vừa xong" : "Just now";
        }

        if (elapsed.TotalMinutes < 60 && local.Date == localNow.Date)
        {
            int minutes = Math.Max(1, (int)elapsed.TotalMinutes);
            return locale == AppLocale.Vietnamese
                ? string.Create(CultureInfo.InvariantCulture, $"{minutes} phút")
                : string.Create(CultureInfo.InvariantCulture, $"{minutes}m");
        }

        if (local.Date == localNow.Date)
        {
            return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        if (local.Date == localNow.Date.AddDays(-1))
        {
            return locale == AppLocale.Vietnamese ? "Hôm qua" : "Yesterday";
        }

        return local.ToString(locale == AppLocale.Vietnamese ? "dd/MM" : "MM/dd", CultureInfo.InvariantCulture);
    }

    /// <summary>Formats a date-separator pill inside the message timeline.</summary>
    public static string FormatDateHeader(DateTimeOffset timestampUtc, DateTimeOffset nowUtc, AppLocale locale)
    {
        DateTimeOffset local = timestampUtc.ToLocalTime();
        DateTimeOffset localNow = nowUtc.ToLocalTime();

        if (local.Date == localNow.Date)
        {
            return locale == AppLocale.Vietnamese
                ? string.Create(CultureInfo.InvariantCulture, $"Hôm nay, {local:dd/MM}")
                : string.Create(CultureInfo.InvariantCulture, $"Today, {local:MMM dd}");
        }

        if (local.Date == localNow.Date.AddDays(-1))
        {
            return locale == AppLocale.Vietnamese
                ? string.Create(CultureInfo.InvariantCulture, $"Hôm qua, {local:dd/MM}")
                : string.Create(CultureInfo.InvariantCulture, $"Yesterday, {local:MMM dd}");
        }

        return local.ToString(
            locale == AppLocale.Vietnamese ? "dd 'tháng' MM, yyyy" : "MMM dd, yyyy",
            CultureInfo.InvariantCulture);
    }

    /// <summary>Formats a compact <c>HH:mm</c> clock string for message bubbles.</summary>
    public static string FormatClock(DateTimeOffset timestampUtc)
        => timestampUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
}
