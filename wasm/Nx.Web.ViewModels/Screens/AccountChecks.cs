// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens;

/// <summary>The rules of <see cref="AccountCheck"/> and the address of the member list that carries one.</summary>
public static class AccountChecks
{
    private const string Page = "members";
    private const string Parameter = "check";
    private const string AccountsView = "view=accounts";
    private const long DayMs = 24L * 60 * 60 * 1000;

    // The values in the address; a link that was shared has to keep working, so they are never renamed.
    private static readonly (AccountCheck Check, string Value)[] s_values =
    [
        (AccountCheck.NotYetIn, "not-yet-in"),
        (AccountCheck.Unseen30Days, "unseen-30"),
        (AccountCheck.Unseen90Days, "unseen-90"),
        (AccountCheck.RoleEnding, "role-ending"),
        (AccountCheck.Elevated, "elevated"),
    ];

    /// <summary>Returns the value of <paramref name="check"/> in the address; empty for every account.</summary>
    public static string Value(AccountCheck check)
        => s_values.FirstOrDefault(v => v.Check == check).Value ?? string.Empty;

    /// <summary>Returns the choice named by <paramref name="value"/>; an unknown one means every account.</summary>
    public static AccountCheck Parse(string? value)
        => s_values.FirstOrDefault(v => string.Equals(v.Value, value, StringComparison.Ordinal)).Check;

    /// <summary>
    /// Returns the account list with <paramref name="check"/> chosen, relative to the base of the portal. For a reader of
    /// staff records the bare page is the employees, so the accounts are named there.
    /// </summary>
    public static string Address(AccountCheck check, bool readsRecords = false)
        => check != AccountCheck.All ? Page + "?" + Parameter + "=" + Value(check)
            : readsRecords ? Page + "?" + AccountsView
            : Page;

    /// <summary>
    /// Returns whether <paramref name="relative"/>, a list address, means the accounts: <c>view=accounts</c> or any
    /// <c>check</c>.
    /// </summary>
    public static bool MeansAccounts(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        string beforeFragment = relative.Split('#')[0];
        int start = beforeFragment.IndexOf('?', StringComparison.Ordinal);
        return start >= 0 && beforeFragment[(start + 1)..].Split('&')
            .Any(static pair => pair == AccountsView || pair.StartsWith(Parameter + "=", StringComparison.Ordinal));
    }

    /// <summary>Returns whether <paramref name="relative"/> is the member list itself.</summary>
    public static bool IsListAddress(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        return relative.Split('?', '#')[0].TrimEnd('/') == Page;
    }

    /// <summary>Returns the choice the query string of <paramref name="relative"/> names.</summary>
    public static AccountCheck FromAddress(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        string beforeFragment = relative.Split('#')[0];
        int start = beforeFragment.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            return AccountCheck.All;
        }

        foreach (string pair in beforeFragment[(start + 1)..].Split('&'))
        {
            if (pair.StartsWith(Parameter + "=", StringComparison.Ordinal))
            {
                return Parse(Uri.UnescapeDataString(pair[(Parameter.Length + 1)..]));
            }
        }

        return AccountCheck.All;
    }

    /// <summary>
    /// Returns whether an account is not yet in: enabled, and never signed in or still on the temporary password. The
    /// figure of the overview and the list behind it both ask here.
    /// </summary>
    public static bool IsNotYetIn(MemberStatus? status, long lastSeenAtUnixMs, bool mustChangePassword)
        => status != MemberStatus.Disabled && (lastSeenAtUnixMs <= 0 || mustChangePassword);

    /// <summary>
    /// Returns whether <paramref name="member"/> belongs to <paramref name="check"/> at <paramref name="nowUnixMs"/>.
    /// An erased account belongs to none but <see cref="AccountCheck.All"/>.
    /// </summary>
    /// <param name="member">A row of the administrative list.</param>
    /// <param name="check">The choice.</param>
    /// <param name="nowUnixMs">The present time.</param>
    /// <param name="elevatedSlugs">The roles of the administrator tier or above.</param>
    public static bool Matches(MemberRow member, AccountCheck check, long nowUnixMs, HashSet<string> elevatedSlugs)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(elevatedSlugs);
        return check == AccountCheck.All || (!member.IsErased && check switch
        {
            AccountCheck.NotYetIn => IsNotYetIn(member.Status, member.LastSeenAtUnixMs, member.MustChangePassword),
            AccountCheck.Unseen30Days => IsUnseen(member, nowUnixMs - (30 * DayMs)),
            AccountCheck.Unseen90Days => IsUnseen(member, nowUnixMs - (90 * DayMs)),
            AccountCheck.RoleEnding => member.RoleGrants.Any(g => g.ExpiresAtUnixMs > nowUnixMs && g.ExpiresAtUnixMs <= nowUnixMs + (7 * DayMs)),
            AccountCheck.Elevated => member.RoleGrants.Any(g => Holds(g, nowUnixMs) && elevatedSlugs.Contains(g.Slug)),
            AccountCheck.All => true,
            _ => false,
        });
    }

    // An account with a live session is in use, even while nothing is being written for it.
    private static bool IsUnseen(MemberRow member, long beforeUnixMs)
        => member.Status != MemberStatus.Disabled && member.ActiveSessionCount == 0
            && member.LastSeenAtUnixMs > 0 && member.LastSeenAtUnixMs < beforeUnixMs;

    private static bool Holds(RoleGrantWire grant, long nowUnixMs) => grant.ExpiresAtUnixMs == 0 || grant.ExpiresAtUnixMs > nowUnixMs;
}
