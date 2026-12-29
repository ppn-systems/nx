// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Whole days of the device's calendar as instants, also on days the clocks change.</summary>
public static class LocalDays
{
    /// <summary>The device's day that <paramref name="instant"/> falls on.</summary>
    public static DateTime Of(DateTimeOffset instant, TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTime(instant, zone).Date;

    /// <summary>The instant <paramref name="day"/> begins.</summary>
    public static DateTimeOffset Start(DateTime day, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        DateTime midnight = DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified);

        // In a few zones the clocks skip midnight itself.
        while (zone.IsInvalidTime(midnight))
        {
            midnight = midnight.AddMinutes(30);
        }

        // Where the clocks go back over midnight, the day begins the first time it is midnight.
        return zone.IsAmbiguousTime(midnight)
            ? new DateTimeOffset(midnight, zone.GetAmbiguousTimeOffsets(midnight).Max()).ToUniversalTime()
            : new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, zone), TimeSpan.Zero);
    }
}
