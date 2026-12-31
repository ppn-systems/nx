// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.Crm.Reports;

/// <summary>The period of the statistics page.</summary>
public enum CarePeriodChoice
{
    /// <summary>Today.</summary>
    Today,

    /// <summary>The last 7 days, today included.</summary>
    Week,

    /// <summary>The last 30 days.</summary>
    Month,

    /// <summary>The last 90 days.</summary>
    Quarter,

    /// <summary>Days the member picks.</summary>
    Own,
}

/// <summary>
/// The days of the customer-care figures, shared by <c>/statistics</c> and the overview: cut at midnight of the viewer's present
/// offset from UTC, in whole quarter hours, as the server counts.
/// </summary>
internal static class CareDays
{
    public static DateOnly Today(TimeProvider time)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).DateTime);

    public static int OffsetMinutes(TimeProvider time)
        => (int)Math.Round(time.LocalTimeZone.GetUtcOffset(time.GetUtcNow()).TotalMinutes / 15) * 15;

    /// <summary>The request bounds of the days <paramref name="first"/> to <paramref name="last"/>, both included.</summary>
    public static (long From, long To, int Offset) Bounds(TimeProvider time, DateOnly first, DateOnly last)
    {
        int offset = OffsetMinutes(time);
        return (Midnight(first, offset), Midnight(last.AddDays(1), offset), offset);
    }

    private static long Midnight(DateOnly day, int offsetMinutes)
        => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromMinutes(offsetMinutes)).ToUnixTimeMilliseconds();
}
