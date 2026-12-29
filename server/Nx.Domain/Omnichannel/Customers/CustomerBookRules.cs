// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;

namespace Nx.Domain.Omnichannel.Customers;

/// <summary>Limits and rules of the book of all customers.</summary>
public static class CustomerBookRules
{
    /// <summary>Most rows of a page.</summary>
    public const int PageSize = 50;

    /// <summary>How far matching customers are counted.</summary>
    public const int CountCap = 1_000;

    /// <summary>Most customers of one export; a search that matches more must be filtered further.</summary>
    public const int ExportCap = 10_000;

    /// <summary>Most rows of a page of an export.</summary>
    public const int ExportPageSize = 100;

    /// <summary>How long an export waits for its next page before it is dropped.</summary>
    public static readonly TimeSpan ExportIdle = TimeSpan.FromMinutes(10);

    /// <summary>Most characters of a name the book orders and searches by; the column <c>name_folded</c> is cut to it.</summary>
    public const int NameKeyLength = 200;

    /// <summary>Fewest digits of a search that looks in phone numbers.</summary>
    public const int MinPhoneDigits = 4;

    /// <summary>Most characters of a search.</summary>
    public const int MaxTextLength = 100;

    /// <summary>Most holders of one phone number that are looked at when a customer is added.</summary>
    public const int MaxPhoneHolders = 20;

    private const int ShownDigits = 3;
    private const string Mask = "•••";

    /// <summary>A request for no particular number gets a full page.</summary>
    public static int ClampLimit(int limit) => limit <= 0 ? PageSize : Math.Min(limit, PageSize);

    /// <summary>A phone as a list shows it: its last three digits only; empty without a phone.</summary>
    public static string MaskPhone(string lastDigits)
    {
        ArgumentNullException.ThrowIfNull(lastDigits);
        return lastDigits.Length == 0 ? string.Empty : Mask + lastDigits[Math.Max(0, lastDigits.Length - ShownDigits)..];
    }

    /// <summary>
    /// The digits a search looks for in phone numbers: empty unless the text is only a number of at least
    /// <see cref="MinPhoneDigits"/> digits. <c>+84</c> reads as the <c>0</c> that numbers are stored with.
    /// </summary>
    public static string PhoneDigits(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string source = text.StartsWith("+84", StringComparison.Ordinal) ? "0" + text[3..] : text;
        StringBuilder digits = new(source.Length);
        foreach (char c in source)
        {
            if (c is >= '0' and <= '9')
            {
                _ = digits.Append(c);
            }
            else if (c is not (' ' or '.' or '-' or '+' or '(' or ')'))
            {
                return string.Empty;
            }
        }

        return digits.Length < MinPhoneDigits ? string.Empty : digits.ToString();
    }

    /// <summary>
    /// No birthday (all zero), or a day and month that exist, with the year either not given (<c>0</c>, when 29 February is a
    /// day) or from 1900 to 2100.
    /// </summary>
    public static bool IsValidBirthday(byte day, byte month, short year)
    {
        if (day == 0 && month == 0 && year == 0)
        {
            return true;
        }

        if (month is < 1 or > 12 || day < 1 || (year != 0 && year is < 1900 or > 2100))
        {
            return false;
        }

        // 2000 is a leap year, so it allows every day a month can have.
        return day <= DateTime.DaysInMonth(year == 0 ? 2000 : year, month);
    }
}
