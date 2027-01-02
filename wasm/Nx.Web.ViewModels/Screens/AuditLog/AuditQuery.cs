// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.Contracts.Identity.Audit;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>A quick date range of the audit page; <see cref="Custom"/> is any other range.</summary>
public enum AuditRange
{
    /// <summary>Today only.</summary>
    Today,

    /// <summary>The last seven days, today included.</summary>
    Week,

    /// <summary>The last thirty days, today included.</summary>
    Month,

    /// <summary>Dates chosen by hand.</summary>
    Custom,
}

/// <summary>
/// The filters of the audit page, and their form in the page address. The address holds dates, numbers, fixed words and
/// ids only: never a name or an e-mail address. <c>before</c> and <c>after</c> are the place in the list: the id of the
/// entry the shown ones are older than, or directly newer than; never both.
/// </summary>
public sealed record AuditQuery(
    DateOnly From,
    DateOnly To,
    AuditQuestion Question = AuditQuestion.None,
    AuditAction Action = AuditAction.None,
    Guid ActorMemberId = default,
    Guid TargetMemberId = default,
    Guid BeforeId = default,
    Guid AfterId = default)
{
    private const string Page = "audit";
    private const string DateFormat = "yyyy-MM-dd";
    private static readonly DateOnly s_minDate = new(2000, 1, 1);
    private static readonly DateOnly s_maxDate = new(2100, 12, 31);

    /// <summary>The ready questions, in the order they are offered.</summary>
    public static readonly AuditQuestion[] Questions =
        [AuditQuestion.SignIns, AuditQuestion.Roles, AuditQuestion.Accounts, AuditQuestion.Oversee, AuditQuestion.Channels];

    /// <summary>The default view: the last seven days, no other filter.</summary>
    public static AuditQuery Default(DateOnly today) => new AuditQuery(today, today).WithRange(AuditRange.Week, today);

    /// <summary>These filters from the newest entry: the same question without its place in the list.</summary>
    public AuditQuery Filters => this with { BeforeId = default, AfterId = default };

    /// <summary>What was done to one member over the last thirty days: where a member's page links to.</summary>
    public static AuditQuery About(Guid memberId, DateOnly today)
        => Default(today).WithRange(AuditRange.Month, today) with { TargetMemberId = memberId };

    /// <summary>The actions a ready question covers.</summary>
    public static IReadOnlyList<AuditAction> ActionsOf(AuditQuestion question) => question switch
    {
        AuditQuestion.SignIns => [AuditAction.PasswordSignInFailed, AuditAction.SignInLockedOut],
        AuditQuestion.Roles => [AuditAction.CustomRoleUpserted, AuditAction.CustomRoleDeleted, AuditAction.MemberRolesUpdated],
        AuditQuestion.Accounts => [AuditAction.MemberDisabled, AuditAction.MemberErased, AuditAction.ContactErased],
        AuditQuestion.Oversee => [AuditAction.ChatOverseeRoomsListed, AuditAction.ChatOverseeRoomRead],
        AuditQuestion.Channels =>
        [
            AuditAction.ChannelAccountManagerSet,
            AuditAction.ChannelAccountManagerCleared,
            AuditAction.ChannelAccountConnected,
            AuditAction.ChannelAccountDisconnected,
            AuditAction.ChannelAccountRelogin,
            AuditAction.ChannelAccountTokenUpdated,
            AuditAction.ChannelAccountWarningAccepted,
        ],
        AuditQuestion.None => [],
        _ => [],
    };

    /// <summary>Returns whether the dates can be asked for.</summary>
    public static bool IsValidRange(DateOnly from, DateOnly to)
        => from >= s_minDate && to <= s_maxDate && from <= to;

    /// <summary>Which quick range the dates are, seen from <paramref name="today"/>.</summary>
    public AuditRange RangeOn(DateOnly today)
        => this.To != today ? AuditRange.Custom
            : this.From == today ? AuditRange.Today
            : this.From == today.AddDays(-6) ? AuditRange.Week
            : this.From == today.AddDays(-29) ? AuditRange.Month
            : AuditRange.Custom;

    /// <summary>The same filters over a quick range; <see cref="AuditRange.Custom"/> keeps the dates.</summary>
    public AuditQuery WithRange(AuditRange range, DateOnly today) => range switch
    {
        AuditRange.Today => this with { From = today, To = today },
        AuditRange.Week => this with { From = today.AddDays(-6), To = today },
        AuditRange.Month => this with { From = today.AddDays(-29), To = today },
        AuditRange.Custom => this,
        _ => this,
    };

    /// <summary>
    /// The page address of these filters. Only the default view has no parameters; every other one carries its dates,
    /// so that a shared link shows the same days later.
    /// </summary>
    public string ToAddress(DateOnly today)
    {
        if (this == Default(today))
        {
            return Page;
        }

        string address = string.Create(
            CultureInfo.InvariantCulture,
            $"{Page}?from={this.From.ToString(DateFormat, CultureInfo.InvariantCulture)}&to={this.To.ToString(DateFormat, CultureInfo.InvariantCulture)}");
        if (this.Question != AuditQuestion.None)
        {
            address += "&question=" + WordOf(this.Question);
        }

        if (this.Action != AuditAction.None)
        {
            address += "&action=" + ((byte)this.Action).ToString(CultureInfo.InvariantCulture);
        }

        if (this.ActorMemberId != Guid.Empty)
        {
            address += "&actor=" + this.ActorMemberId.ToString("D");
        }

        if (this.TargetMemberId != Guid.Empty)
        {
            address += "&target=" + this.TargetMemberId.ToString("D");
        }

        if (this.BeforeId != Guid.Empty)
        {
            address += "&before=" + this.BeforeId.ToString("D");
        }

        if (this.AfterId != Guid.Empty)
        {
            address += "&after=" + this.AfterId.ToString("D");
        }

        return address;
    }

    /// <summary>
    /// Reads the filters of an address. Any bad value makes the whole address fall back to the default view;
    /// parameters this page does not know are ignored.
    /// </summary>
    public static AuditQuery Parse(string? address, DateOnly today)
    {
        AuditQuery fallback = Default(today);
        string text = address ?? string.Empty;
        int start = text.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            return fallback;
        }

        DateOnly? from = null;
        DateOnly? to = null;
        AuditQuery query = fallback;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string pair in text[(start + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            string key = equals < 0 ? pair : pair[..equals];
            string value = equals < 0 ? string.Empty : pair[(equals + 1)..];
            if (key is not ("from" or "to" or "question" or "action" or "actor" or "target" or "before" or "after"))
            {
                continue;
            }

            if (!seen.Add(key))
            {
                return fallback;
            }

            switch (key)
            {
                case "from" when TryDate(value, out DateOnly date):
                    from = date;
                    break;
                case "to" when TryDate(value, out DateOnly date):
                    to = date;
                    break;
                case "question" when Array.Find(Questions, q => WordOf(q) == value) is var question and not AuditQuestion.None:
                    query = query with { Question = question };
                    break;
                case "action" when byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out byte number)
                    && AuditText.IsKnown((AuditAction)number):
                    query = query with { Action = (AuditAction)number };
                    break;
                case "actor" when Guid.TryParseExact(value, "D", out Guid actor) && actor != Guid.Empty:
                    query = query with { ActorMemberId = actor };
                    break;
                case "target" when Guid.TryParseExact(value, "D", out Guid target) && target != Guid.Empty:
                    query = query with { TargetMemberId = target };
                    break;
                case "before" when Guid.TryParseExact(value, "D", out Guid before) && before != Guid.Empty:
                    query = query with { BeforeId = before };
                    break;
                case "after" when Guid.TryParseExact(value, "D", out Guid after) && after != Guid.Empty:
                    query = query with { AfterId = after };
                    break;
                default:
                    return fallback;
            }
        }

        if ((from is null) != (to is null) || (query.Question != AuditQuestion.None && query.Action != AuditAction.None)
            || (query.BeforeId != Guid.Empty && query.AfterId != Guid.Empty))
        {
            return fallback;
        }

        if (from is { } first && to is { } last)
        {
            if (!IsValidRange(first, last))
            {
                return fallback;
            }

            query = query with { From = first, To = last };
        }

        return query;
    }

    private static bool TryDate(string value, out DateOnly date)
        => DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static string WordOf(AuditQuestion question) => question switch
    {
        AuditQuestion.SignIns => "signins",
        AuditQuestion.Roles => "roles",
        AuditQuestion.Accounts => "accounts",
        AuditQuestion.Oversee => "oversee",
        AuditQuestion.Channels => "channels",
        AuditQuestion.None => string.Empty,
        _ => string.Empty,
    };
}
