// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>Reads and writes the figures typed into the forms of a staff record.</summary>
public static class StaffFigures
{
    private static readonly char[] s_groupSeparators = ['.', ',', ' ', '\u00a0', '\u202f'];

    /// <summary>Returns whether a date is none, or one the server takes.</summary>
    public static bool IsAllowedDate(int value)
        => value == 0 || StaffDates.Read(value) is { Year: >= StaffLimits.MinYear and <= StaffLimits.MaxYear };

    /// <summary>
    /// Reads a salary: digits, alone or in groups of three. Anything else, "1,5" for one, is refused rather than guessed.
    /// </summary>
    public static bool TryReadSalary(string text, out long salary)
    {
        ArgumentNullException.ThrowIfNull(text);
        salary = 0;
        string trimmed = text.Trim();
        string[] groups = trimmed.Split(s_groupSeparators);
        if (groups.Length > 1)
        {
            char separator = trimmed[groups[0].Length];
            for (int i = 0, at = groups[0].Length; i < groups.Length - 1; i++, at += groups[i].Length + 1)
            {
                if (trimmed[at] != separator || groups[i + 1].Length != 3)
                {
                    return false;
                }
            }

            if (groups[0].Length is < 1 or > 3)
            {
                return false;
            }
        }

        return long.TryParse(string.Concat(groups), NumberStyles.None, CultureInfo.InvariantCulture, out salary)
            && salary <= StaffLimits.MaxSalary;
    }

    /// <summary>Reads days or hours with at most one decimal, after a comma or a point, as tenths.</summary>
    public static bool TryReadTenths(string text, int most, out int tenths)
    {
        ArgumentNullException.ThrowIfNull(text);
        tenths = 0;
        string[] parts = text.Trim().Split(',', '.');
        if (parts.Length > 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int whole)
            || whole > most / 10
            || (parts.Length == 2 && (parts[1].Length != 1 || !char.IsAsciiDigit(parts[1][0]))))
        {
            return false;
        }

        tenths = (whole * 10) + (parts.Length == 2 ? parts[1][0] - '0' : 0);
        return tenths <= most;
    }

    /// <summary>Returns tenths as the chosen language writes them.</summary>
    public static string ShowTenths(int tenths) => (tenths / 10m).ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>Returns a salary as the chosen language writes it.</summary>
    public static string ShowSalary(long salary) => salary.ToString("N0", CultureInfo.CurrentCulture);
}
