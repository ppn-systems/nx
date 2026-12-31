// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>
/// Calendar dates of a staff record, on the wire as <c>yyyymmdd</c> with 0 for none. They never pass through a time zone.
/// "Today" is the server's: the UTC date.
/// </summary>
public static class StaffDates
{
    private const string InputFormat = "yyyy-MM-dd";

    /// <summary>Returns the UTC date of now.</summary>
    public static int Today(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return Wire(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
    }

    /// <summary>Returns <paramref name="date"/> as <c>yyyymmdd</c>.</summary>
    public static int Wire(DateOnly date) => (date.Year * 10_000) + (date.Month * 100) + date.Day;

    /// <summary>Returns the date of a wire value, or null when it is none or no real date.</summary>
    public static DateOnly? Read(int value)
    {
        int year = value / 10_000;
        int month = value / 100 % 100;
        int day = value % 100;
        return value > 0 && year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateOnly(year, month, day)
            : null;
    }

    /// <summary>Returns the value of a date input; empty for none.</summary>
    public static string ToInput(int value) => Read(value)?.ToString(InputFormat, CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Reads what a date input holds; 0 when it is empty or unreadable.</summary>
    public static int FromInput(string? value)
        => DateOnly.TryParseExact(value, InputFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date) ? Wire(date) : 0;

    /// <summary>Returns the date as the chosen language writes it; empty for none.</summary>
    public static string Show(int value) => Read(value)?.ToString("d", CultureInfo.CurrentCulture) ?? string.Empty;
}
