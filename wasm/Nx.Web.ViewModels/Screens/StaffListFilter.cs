// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The filters of the list of people. They stand in the address as fixed keywords, so that a reload and the way back keep
/// them; the typed search text never does.
/// </summary>
/// <param name="Employment">Who works here (the default), who left, or everybody.</param>
/// <param name="MissingOnly">Only people whose details lack something.</param>
/// <param name="ExpiringDays">Contracts expired or expiring within 30 or 60 days; 0 is off.</param>
/// <param name="SignIn">Whether and how the person signs in.</param>
public sealed record StaffListFilter(
    StaffEmploymentFilter Employment = StaffEmploymentFilter.Working,
    bool MissingOnly = false,
    int ExpiringDays = 0,
    PeopleSignInFilter SignIn = PeopleSignInFilter.All)
{
    // Beside the values of AccountCheck, which a shared link keeps using and are therefore never renamed.
    private static readonly (PeopleSignInFilter SignIn, string Value)[] s_signIn =
    [
        (PeopleSignInFilter.NoSignIn, "no-sign-in"),
        (PeopleSignInFilter.NotYetIn, AccountChecks.Value(AccountCheck.NotYetIn)),
        (PeopleSignInFilter.Locked, "locked"),
        (PeopleSignInFilter.Unseen30Days, AccountChecks.Value(AccountCheck.Unseen30Days)),
        (PeopleSignInFilter.Unseen90Days, AccountChecks.Value(AccountCheck.Unseen90Days)),
        (PeopleSignInFilter.RoleEnding, AccountChecks.Value(AccountCheck.RoleEnding)),
        (PeopleSignInFilter.Elevated, AccountChecks.Value(AccountCheck.Elevated)),
    ];

    /// <summary>Returns the query string that names the filters, with its <c>?</c>; empty for the defaults.</summary>
    public string ToQueryString()
    {
        string check = s_signIn.FirstOrDefault(v => v.SignIn == this.SignIn).Value ?? string.Empty;

        // With a check, an address without "work" means everybody, so the default has to be named there.
        string work = this.Employment == StaffEmploymentFilter.Left ? "&work=left"
            : this.Employment == StaffEmploymentFilter.All ? (check.Length == 0 ? "&work=all" : string.Empty)
            : check.Length == 0 ? string.Empty : "&work=working";
        string missing = this.MissingOnly ? "&missing=1" : string.Empty;
        string contract = this.ExpiringDays switch { 30 => "&contract=30", 60 => "&contract=60", _ => string.Empty };
        string query = work + missing + contract + (check.Length == 0 ? string.Empty : "&check=" + check);
        return query.Length == 0 ? string.Empty : "?" + query[1..];
    }

    /// <summary>
    /// Reads the filters of an address; anything unknown is the default. A <c>check</c> without <c>work</c> means
    /// everybody, so that a figure that counts every account and the list behind it agree.
    /// </summary>
    public static StaffListFilter FromAddress(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        StaffListFilter filter = new();
        string beforeFragment = relative.Split('#')[0];
        int start = beforeFragment.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            return filter;
        }

        bool work = false;
        bool check = false;
        foreach (string pair in beforeFragment[(start + 1)..].Split('&'))
        {
            work |= pair is "work=left" or "work=all" or "work=working";
            if (pair.StartsWith("check=", StringComparison.Ordinal))
            {
                check = true;
                string value = pair["check=".Length..];
                filter = filter with { SignIn = s_signIn.FirstOrDefault(v => v.Value == value).SignIn };
                continue;
            }

            filter = pair switch
            {
                "work=left" => filter with { Employment = StaffEmploymentFilter.Left },
                "work=all" => filter with { Employment = StaffEmploymentFilter.All },
                "work=working" => filter with { Employment = StaffEmploymentFilter.Working },
                "missing=1" => filter with { MissingOnly = true },
                "contract=30" => filter with { ExpiringDays = 30 },
                "contract=60" => filter with { ExpiringDays = 60 },
                _ => filter,
            };
        }

        return check && !work ? filter with { Employment = StaffEmploymentFilter.All } : filter;
    }
}
