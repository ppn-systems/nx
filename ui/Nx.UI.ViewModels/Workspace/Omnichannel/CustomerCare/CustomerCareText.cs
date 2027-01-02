// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>How amounts, task times, task kinds and lost reasons are written.</summary>
public static class CustomerCareText
{
    /// <summary>Most digits an amount has.</summary>
    public const int MaxAmountDigits = 13;

    /// <summary>The sign of the dong, as amounts and amount fields show it.</summary>
    public const string MoneySign = "\u20AB";

    private const long Billion = 1_000_000_000;
    private const long SmallestSuggestion = 100_000;
    private const int MaxSuggestions = 3;
    private const int DigitsWithoutSuggestions = 7;

    /// <summary>
    /// An amount in full: every digit, then the sign, never apart from it. A sum may be longer than anything typed, so
    /// the limit of <see cref="Group"/> does not apply.
    /// </summary>
    public static string Money(long amount)
        => amount.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') + "\u00A0" + MoneySign;

    /// <summary>
    /// What a few typed digits may mean: the three smallest of the number times a thousand, ten thousand and so on that
    /// lie between a hundred thousand and a billion. None from seven digits on.
    /// </summary>
    public static long[] Suggestions(string? typed)
    {
        List<long> suggestions = [];
        if (ParseAmount(typed) is not { } number || number == 0
            || Group(typed).Count(char.IsAsciiDigit) >= DigitsWithoutSuggestions)
        {
            return [.. suggestions];
        }

        for (long value = number * 1000; value <= Billion && suggestions.Count < MaxSuggestions; value *= 10)
        {
            if (value >= SmallestSuggestion)
            {
                suggestions.Add(value);
            }
        }

        return [.. suggestions];
    }

    /// <summary>Digits of <paramref name="text"/> grouped in threes with dots, as whole dong are written.</summary>
    public static string Group(string? text)
    {
        StringBuilder digits = new();
        foreach (char c in text ?? string.Empty)
        {
            if (char.IsAsciiDigit(c) && digits.Length < MaxAmountDigits)
            {
                _ = digits.Append(c);
            }
        }

        for (int i = digits.Length - 3; i > 0; i -= 3)
        {
            _ = digits.Insert(i, '.');
        }

        return digits.ToString();
    }

    /// <summary>
    /// The digits of a pasted amount of whole dong, alone or grouped in threes by one kind of separator, with or without
    /// the currency sign. False for anything else: rewriting it could change the amount by a factor.
    /// </summary>
    public static bool TryReadPasted(string? text, out string digits)
    {
        string value = (text ?? string.Empty).Trim();
        foreach (string sign in (string[])["VND", "\u0111", "d", MoneySign])
        {
            if (value.EndsWith(sign, StringComparison.OrdinalIgnoreCase))
            {
                value = value[..^sign.Length].TrimEnd();
                break;
            }
        }

        digits = string.Empty;
        StringBuilder read = new();
        char separator = '\0';
        int group = 0;
        foreach (char c in value)
        {
            if (char.IsAsciiDigit(c))
            {
                _ = read.Append(c);
                group++;
                continue;
            }

            bool first = separator == '\0';
            if (c is not ('.' or ',' or ' ' or '\u00A0' or '\u202F') || (first ? group is 0 or > 3 : c != separator || group != 3))
            {
                return false;
            }

            separator = c;
            group = 0;
        }

        if (read.Length is 0 or > MaxAmountDigits || (separator != '\0' && group != 3))
        {
            return false;
        }

        digits = read.ToString();
        return true;
    }

    /// <summary>The amount the text names, or <see langword="null"/> when it names none.</summary>
    public static long? ParseAmount(string? text)
        => long.TryParse(Group(text).Replace(".", string.Empty, StringComparison.Ordinal), NumberStyles.None, CultureInfo.InvariantCulture, out long amount)
            ? amount
            : null;

    /// <summary>A stored amount as the fields show it.</summary>
    public static string Amount(long? amount)
        => amount is { } value ? Group(value.ToString(CultureInfo.InvariantCulture)) : string.Empty;

    internal static string Kind(FollowUpKind kind, LocalizationService loc) => loc.Get(kind switch
    {
        FollowUpKind.Message => nameof(LocalizationService.CareKindMessage),
        FollowUpKind.Call => nameof(LocalizationService.CareKindCall),
        FollowUpKind.Meet => nameof(LocalizationService.CareKindMeet),
        FollowUpKind.Other => nameof(LocalizationService.CareKindOther),
        _ => nameof(LocalizationService.CareKindOther),
    });

    internal static string Reason(DealLostReason reason, LocalizationService loc) => loc.Get(reason switch
    {
        DealLostReason.Price => nameof(LocalizationService.CareReasonPrice),
        DealLostReason.NotNow => nameof(LocalizationService.CareReasonNotNow),
        DealLostReason.BoughtElsewhere => nameof(LocalizationService.CareReasonElsewhere),
        DealLostReason.NoAnswer => nameof(LocalizationService.CareReasonNoAnswer),
        DealLostReason.Merged => nameof(LocalizationService.CareReasonMerged),
        DealLostReason.None or DealLostReason.Other or _ => nameof(LocalizationService.CareReasonOther),
    });

    /// <summary>When a task is due, in this device's time: today, tomorrow or the date.</summary>
    internal static string Due(DateTimeOffset due, TimeProvider time, LocalizationService loc)
    {
        DateTime local = TimeZoneInfo.ConvertTime(due, time.LocalTimeZone).DateTime;
        DateTime today = TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).Date;
        string key = local.Date == today ? nameof(LocalizationService.CareDueTodayFormat)
            : local.Date == today.AddDays(1) ? nameof(LocalizationService.CareDueTomorrowFormat)
            : nameof(LocalizationService.CareDueDateFormat);
        return loc.Format(key, local);
    }
}
