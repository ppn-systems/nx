// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Domain.Identity.StaffRecords;

/// <summary>Limits of staff records and the checks of their values.</summary>
public static class StaffRecordPolicy
{
    /// <summary>Longest name.</summary>
    public const int MaxName = 128;

    /// <summary>Longest code or number.</summary>
    public const int MaxCode = 32;

    /// <summary>Longest other text.</summary>
    public const int MaxText = 200;

    /// <summary>Longest text of an event and of the leaving reason.</summary>
    public const int MaxLongText = 1_000;

    /// <summary>Rows a page of the list holds.</summary>
    public const int PageSize = 50;

    // The rows per kind keep the largest detail reply under 1 MiB.

    /// <summary>Most contracts and annexes of one record.</summary>
    public const int MaxContracts = 100;

    /// <summary>Most pay rows of one record.</summary>
    public const int MaxPayRows = 100;

    /// <summary>Most events of one record.</summary>
    public const int MaxEvents = 150;

    /// <summary>Most years of one record.</summary>
    public const int MaxYears = 80;

    /// <summary>Largest salary.</summary>
    public const long MaxSalary = 999_999_999_999_999;

    /// <summary>Largest days off of a year, in tenths.</summary>
    public const int MaxDaysOffTenths = 3_660;

    /// <summary>Largest overtime of a year, in tenths of hours.</summary>
    public const int MaxOvertimeTenths = 87_840;

    /// <summary>Earliest year of a date.</summary>
    public const int MinYear = 1900;

    /// <summary>Latest year of a date.</summary>
    public const int MaxYear = 2999;

    /// <summary>Longest retention term.</summary>
    public const int MaxRetentionMonths = 1_200;

    /// <summary>Widest "expires within" filter.</summary>
    public const int MaxExpiringDays = 36_500;

    // The lead times of a reminder stand in its statement, beside the dates they are counted from.

    /// <summary>Days before its due date from which a reminder can no longer be hidden.</summary>
    public const int ReminderLastDays = 7;

    /// <summary>Days after which a hidden reminder of something that is over comes back.</summary>
    public const int ReminderOverDays = 90;

    /// <summary>
    /// The day a reminder due on <paramref name="due"/> comes back when it is hidden on <paramref name="today"/>, or null
    /// when it is too late to hide it. Nothing is hidden for ever.
    /// </summary>
    public static DateOnly? ReminderReturn(StaffReminderKind kind, DateOnly due, DateOnly today)
    {
        if (kind == StaffReminderKind.Retention || today > due)
        {
            return today.AddDays(ReminderOverDays);
        }

        DateOnly last = due.AddDays(-ReminderLastDays);
        return today < last ? last : null;
    }

    /// <summary>Reads a date sent as <c>yyyymmdd</c>; <c>0</c> is none. False when it is not a real date.</summary>
    public static bool TryReadDate(int value, out DateOnly? date)
    {
        date = null;
        if (value == 0)
        {
            return true;
        }

        int year = value / 10_000;
        int month = value / 100 % 100;
        int day = value % 100;
        if (value < 0 || year < MinYear || year > MaxYear || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }

    /// <summary>A date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    public static int ToWireDate(DateOnly? date)
        => date is { } d ? (d.Year * 10_000) + (d.Month * 100) + d.Day : 0;

    /// <summary>
    /// Trims <paramref name="value"/> and accepts it when it fits <paramref name="max"/> and holds only characters that can be
    /// stored; line breaks and tabs only with <paramref name="multiline"/>.
    /// </summary>
    public static bool TryNormalizeText(string? value, int max, bool multiline, out string normalized)
    {
        normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length > max)
        {
            return false;
        }

        for (int i = 0; i < normalized.Length; i++)
        {
            char c = normalized[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= normalized.Length || !char.IsLowSurrogate(normalized[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c) || (char.IsControl(c) && !(multiline && c is '\n' or '\r' or '\t')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A salary at a fixed width, so that the length of its ciphertext says nothing.</summary>
    public static string SalaryText(long salary) => salary.ToString("D15", CultureInfo.InvariantCulture);

    /// <summary>Reads what <see cref="SalaryText"/> wrote.</summary>
    public static bool TryReadSalary(string? text, out long salary)
        => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out salary);

    /// <summary>Whether the retention term after <paramref name="leaving"/> has passed on <paramref name="today"/>.</summary>
    public static bool IsRetentionOver(DateOnly? leaving, int months, DateOnly today)
        => leaving is { } date && months > 0 && date.AddMonths(months) < today;
}
