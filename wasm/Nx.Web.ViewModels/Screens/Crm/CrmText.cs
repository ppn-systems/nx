// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Linq;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>The words, amounts and times of the CRM pages. The limits are those the server enforces.</summary>
public static class CrmText
{
    /// <summary>Longest need of a deal.</summary>
    public const int MaxNeedLength = 200;

    /// <summary>Longest note of a task.</summary>
    public const int MaxNoteLength = 200;

    /// <summary>Largest amount of a deal, in whole đồng.</summary>
    public const long MaxAmount = 1_000_000_000_000;

    /// <summary>How far ahead a task may be due.</summary>
    public const int MaxYearsAhead = 2;

    /// <summary>The value of a <c>datetime-local</c> input.</summary>
    public const string InputTimeFormat = "yyyy-MM-dd'T'HH:mm";

    /// <summary>An amount as money reads: thousands apart, then the sign.</summary>
    public static string Money(long amount) => Amount(amount) + "\u00A0\u20AB";

    /// <summary>An amount with its thousands apart; empty when there is none.</summary>
    public static string Amount(long? amount)
        => amount is { } value ? value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') : string.Empty;

    /// <summary>
    /// Reads a typed amount: digits, with dots, commas or spaces between them and the sign of the currency allowed after
    /// them. An empty text is no amount.
    /// </summary>
    public static bool TryReadAmount(string? text, out long? amount)
    {
        amount = null;
        string value = (text ?? string.Empty).Trim().TrimEnd('\u20AB', 'đ', 'Đ').Trim();
        if (value.Length == 0)
        {
            return true;
        }

        string digits = string.Concat(value.Where(static c => c is not ('.' or ',' or ' ' or '\u00A0')));
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long read) || read > MaxAmount)
        {
            return false;
        }

        amount = read;
        return true;
    }

    /// <summary>A phone number as shown before it is asked for: the first two and the last three digits.</summary>
    public static string MaskPhone(string phone)
    {
        ArgumentNullException.ThrowIfNull(phone);
        return phone.Length == 0 ? string.Empty
            : phone.Length < 7 ? "••• •••"
            : phone[..2] + "•• ••• " + phone[^3..];
    }

    /// <summary>Resource key of a reason a deal was lost.</summary>
    public static string ReasonKey(DealLostReason reason)
        => reason switch
        {
            DealLostReason.Price => "Crm_Reason_Price",
            DealLostReason.NotNow => "Crm_Reason_NotNow",
            DealLostReason.BoughtElsewhere => "Crm_Reason_Elsewhere",
            DealLostReason.NoAnswer => "Crm_Reason_NoAnswer",
            DealLostReason.Merged => "Crm_Reason_Merged",
            DealLostReason.None or DealLostReason.Other => "Crm_Reason_Other",
            _ => "Crm_Reason_Other",
        };

    /// <summary>Resource key of a kind of task.</summary>
    public static string KindKey(FollowUpKind kind)
        => kind switch
        {
            FollowUpKind.Message => "Crm_Kind_Message",
            FollowUpKind.Call => "Crm_Kind_Call",
            FollowUpKind.Meet => "Crm_Kind_Meet",
            FollowUpKind.Other => "Crm_Kind_Other",
            _ => "Crm_Kind_Other",
        };

    /// <summary>Whether a refused write was made from something that is no longer so.</summary>
    public static bool IsStale(OpStatus? status) => status is OpStatus.Stale or OpStatus.Conflict;

    /// <summary>Resource key of why a write of a deal or a task was refused.</summary>
    public static string RefusalKey(OpStatus status)
        => IsStale(status) ? "Crm_Error_Stale" : ScreenErrors.ForStatus(status);

    /// <summary>Resource key shown when the pipeline or step a deal was to go into is gone or not the member's to use.</summary>
    public const string TargetError = "Crm_Error_Target";

    /// <summary>Whether the refusal of a move into a pipeline says that the pipeline or step can no longer be used.</summary>
    public static bool IsTargetGone(OpStatus? status) => status is OpStatus.Invalid or OpStatus.Forbidden or OpStatus.NotFound;

    /// <summary>Resource key of why a deal could not be started in, or moved into, another pipeline.</summary>
    public static string TargetRefusalKey(OpStatus status)
        => IsTargetGone(status) ? TargetError : RefusalKey(status);

    /// <summary>The last millisecond of the local day of <paramref name="time"/>, which the server filters "today" by.</summary>
    public static long EndOfDayUnixMs(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return ToUnixMs(LocalNow(time).Date.AddDays(1), time.LocalTimeZone) - 1;
    }

    /// <summary>Where a due time stands: overdue, later today, or on a later day.</summary>
    public static CrmDueState DayOf(long dueAtUnixMs, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return dueAtUnixMs < time.GetUtcNow().ToUnixTimeMilliseconds() ? CrmDueState.Overdue
            : dueAtUnixMs <= EndOfDayUnixMs(time) ? CrmDueState.Today
            : CrmDueState.Later;
    }

    /// <summary>A due time in the local zone: the hour alone today, otherwise the day as well.</summary>
    public static string Due(long dueAtUnixMs, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        DateTimeOffset local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(dueAtUnixMs), time.LocalTimeZone);
        return local.ToString(local.Date == LocalNow(time).Date ? "HH:mm" : "dd/MM HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>How many local days ago a due time was; 0 for one earlier today.</summary>
    public static int DaysLate(long dueAtUnixMs, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        DateTimeOffset local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(dueAtUnixMs), time.LocalTimeZone);
        return Math.Max(0, (LocalNow(time).Date - local.Date).Days);
    }

    /// <summary>A day in the local zone, for the history.</summary>
    public static string Date(long unixMs, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(unixMs), time.LocalTimeZone)
            .ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>The value of a time input for a day from now at an hour.</summary>
    public static string InputTime(TimeProvider time, int days, int hour)
    {
        ArgumentNullException.ThrowIfNull(time);
        return LocalNow(time).Date.AddDays(days).AddHours(hour).ToString(InputTimeFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Reads the value of a time input. False when it is no time, is not ahead of now, or is further ahead than the server
    /// takes.
    /// </summary>
    public static bool TryReadDue(string? text, TimeProvider time, out long dueAtUnixMs)
    {
        ArgumentNullException.ThrowIfNull(time);
        dueAtUnixMs = 0;
        if (!DateTime.TryParseExact(text, InputTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime local)
            || time.LocalTimeZone.IsInvalidTime(local))
        {
            return false;
        }

        dueAtUnixMs = ToUnixMs(local, time.LocalTimeZone);
        return dueAtUnixMs > time.GetUtcNow().ToUnixTimeMilliseconds()
            && dueAtUnixMs <= time.GetUtcNow().AddYears(MaxYearsAhead).ToUnixTimeMilliseconds();
    }

    private static DateTime LocalNow(TimeProvider time) => TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).DateTime;

    // A midnight the zone skips is read an hour later.
    private static long ToUnixMs(DateTime local, TimeZoneInfo zone)
    {
        DateTime wall = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        DateTime utc = TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(wall) ? wall.AddHours(1) : wall, zone);
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
    }
}
