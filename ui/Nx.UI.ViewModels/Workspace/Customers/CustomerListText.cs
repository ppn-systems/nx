// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>Times of the customer list, in the device's local time.</summary>
internal static class CustomerListText
{
    /// <summary>When a task is due: how long it is overdue, today, tomorrow or the date.</summary>
    public static string Due(DateTimeOffset due, TimeProvider time, LocalizationService loc)
    {
        DateTimeOffset now = time.GetUtcNow();
        DateTime local = TimeZoneInfo.ConvertTime(due, time.LocalTimeZone).DateTime;
        DateTime today = LocalDate(now, time);
        if (due <= now)
        {
            int days = (today - local.Date).Days;
            return days <= 0 ? loc.Format(nameof(LocalizationService.CustomerTaskOverdueTodayFormat), local)
                : days == 1 ? loc.CustomerTaskOverdueOneDay
                : loc.Format(nameof(LocalizationService.CustomerTaskOverdueDaysFormat), days);
        }

        string key = local.Date == today ? nameof(LocalizationService.CustomerTaskTodayFormat)
            : local.Date == today.AddDays(1) ? nameof(LocalizationService.CustomerTaskTomorrowFormat)
            : nameof(LocalizationService.CustomerTaskDateFormat);
        return loc.Format(key, local);
    }

    /// <summary>The next local midnight as an instant, also on a day the clocks change.</summary>
    public static DateTimeOffset NextMidnight(TimeProvider time)
        => LocalDays.Start(LocalDate(time.GetUtcNow(), time).AddDays(1), time.LocalTimeZone);

    private static DateTime LocalDate(DateTimeOffset instant, TimeProvider time)
        => TimeZoneInfo.ConvertTime(instant, time.LocalTimeZone).Date;
}
