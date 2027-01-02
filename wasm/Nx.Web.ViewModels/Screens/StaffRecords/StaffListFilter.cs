// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.People;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>
/// The filters of the list of people. They stand in the address as fixed keywords, so that a reload and the way back keep
/// them; the typed search text never does.
/// </summary>
/// <param name="Employment">Who works here (the default), who left, or everybody.</param>
/// <param name="MissingOnly">Only people whose details lack something.</param>
/// <param name="ExpiringDays">Contracts expired or expiring within 30 or 60 days; 0 is off.</param>
/// <param name="SignIn">Whether and how the person signs in.</param>
/// <param name="RetentionOver">Only people whose retention term is over; they have left.</param>
/// <param name="RoleId">Only people who hold this role; empty is everybody.</param>
public sealed record StaffListFilter(
    StaffEmploymentFilter Employment = StaffEmploymentFilter.Working,
    bool MissingOnly = false,
    int ExpiringDays = 0,
    PeopleSignInFilter SignIn = PeopleSignInFilter.All,
    bool RetentionOver = false,
    Guid RoleId = default)
{
    // Beside the values of AccountCheck, which a shared link keeps using and are therefore never renamed.
    private static readonly (PeopleSignInFilter SignIn, string Value)[] s_signIn =
    [
        (PeopleSignInFilter.NoSignIn, "no-sign-in"),
        (PeopleSignInFilter.NotYetIn, AccountCheckRules.Value(AccountCheck.NotYetIn)),
        (PeopleSignInFilter.Locked, "locked"),
        (PeopleSignInFilter.Unseen30Days, AccountCheckRules.Value(AccountCheck.Unseen30Days)),
        (PeopleSignInFilter.Unseen90Days, AccountCheckRules.Value(AccountCheck.Unseen90Days)),
        (PeopleSignInFilter.RoleEnding, AccountCheckRules.Value(AccountCheck.RoleEnding)),
        (PeopleSignInFilter.Elevated, AccountCheckRules.Value(AccountCheck.Elevated)),
    ];

    /// <summary>Returns the keyword of <paramref name="signIn"/> in the address; empty for everybody.</summary>
    public static string Keyword(PeopleSignInFilter signIn) => s_signIn.FirstOrDefault(v => v.SignIn == signIn).Value ?? string.Empty;

    /// <summary>Returns the choice named by <paramref name="keyword"/>; an unknown one means everybody.</summary>
    public static PeopleSignInFilter SignInOf(string? keyword) => s_signIn.FirstOrDefault(v => v.Value == keyword).SignIn;

    /// <summary>Returns the query string that names the filters, with its <c>?</c>; empty for the defaults.</summary>
    public string ToQueryString()
    {
        string check = Keyword(this.SignIn);

        // With a check, an address without "work" means everybody, so the default has to be named there.
        string work = this.Employment == StaffEmploymentFilter.Left ? "&work=left"
            : this.Employment == StaffEmploymentFilter.All ? (check.Length == 0 && !this.RetentionOver ? "&work=all" : string.Empty)
            : check.Length == 0 ? string.Empty : "&work=working";
        string missing = this.MissingOnly ? "&missing=1" : string.Empty;
        string contract = this.ExpiringDays switch { 30 => "&contract=30", 60 => "&contract=60", _ => string.Empty };
        string retention = this.RetentionOver ? "&retention=over" : string.Empty;
        string role = this.RoleId == Guid.Empty ? string.Empty : "&role=" + this.RoleId.ToString("N");
        string query = work + missing + contract + retention + role + (check.Length == 0 ? string.Empty : "&check=" + check);
        return query.Length == 0 ? string.Empty : "?" + query[1..];
    }

    /// <summary>
    /// Reads the filters of an address; anything unknown is the default. A <c>check</c> or <c>retention=over</c> without
    /// <c>work</c> means everybody: a figure that counts every account and the list behind it then agree, and somebody
    /// whose term is over has left. Whoever works here has no term that is over.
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
                filter = filter with { SignIn = SignInOf(value) };
                continue;
            }

            if (pair.StartsWith("role=", StringComparison.Ordinal))
            {
                filter = filter with { RoleId = Guid.TryParseExact(pair["role=".Length..], "N", out Guid id) ? id : Guid.Empty };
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
                "retention=over" => filter with { RetentionOver = true },
                _ => filter,
            };
        }

        if (!work && (check || filter.RetentionOver))
        {
            filter = filter with { Employment = StaffEmploymentFilter.All };
        }

        return filter.Employment == StaffEmploymentFilter.Working ? filter with { RetentionOver = false } : filter;
    }
}
