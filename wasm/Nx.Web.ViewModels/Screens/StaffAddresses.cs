// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens;

/// <summary>The addresses of staff records, relative to the base of the portal: ids and fixed keywords only.</summary>
public static class StaffAddresses
{
    /// <summary>The tab of the personal section, the first one.</summary>
    public const string PersonalTab = "";

    /// <summary>The tab of the work section.</summary>
    public const string WorkTab = "work";

    /// <summary>The tab of the account and its devices.</summary>
    public const string SignInTab = "sign-in";

    private const string Records = "members/records/";

    /// <summary>Returns the address of one record.</summary>
    public static string Record(Guid recordId, string tab = PersonalTab, string query = "")
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(query);
        return Records + recordId + (tab.Length == 0 ? string.Empty : "/" + tab) + query;
    }

    /// <summary>Returns whether <paramref name="relative"/> is the page of a record.</summary>
    public static bool IsRecord(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        return relative.StartsWith(Records, StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns the sign-in tab of a record just created; when the link was refused, the address says so and names the
    /// account, so that the link can be offered again.
    /// </summary>
    public static string Created(StaffCreated created)
    {
        ArgumentNullException.ThrowIfNull(created);
        if (created.LinkErrorKey is null)
        {
            return Record(created.RecordId, SignInTab);
        }

        string why = created.LinkErrorKey switch
        {
            StaffLinking.AccountTaken => "taken",
            "Staff_Error_LinkGone" => "gone",
            _ => "other",
        };
        return Record(created.RecordId, SignInTab, "?refused=" + created.AccountId + "&why=" + why);
    }

    /// <summary>Returns the account whose link was refused, as <see cref="Created"/> names it, or empty.</summary>
    public static (Guid AccountId, string? ErrorKey) Refused(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        Guid account = Guid.Empty;
        string? why = null;
        foreach (string pair in relative.Split('#')[0].Split('?', '&'))
        {
            if (pair.StartsWith("refused=", StringComparison.Ordinal))
            {
                _ = Guid.TryParse(pair["refused=".Length..], out account);
            }
            else if (pair.StartsWith("why=", StringComparison.Ordinal))
            {
                why = pair["why=".Length..] switch
                {
                    "taken" => StaffLinking.AccountTaken,
                    "gone" => "Staff_Error_LinkGone",
                    _ => null,
                };
            }
        }

        return (account, why);
    }
}
