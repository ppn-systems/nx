// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The filters of the employee list. They stand in the address as fixed keywords, so that a reload and the way back keep
/// them; the typed search text never does.
/// </summary>
/// <param name="Employment">Who works here (the default), who left, or everybody.</param>
/// <param name="MissingOnly">Only records that lack something.</param>
/// <param name="ExpiringDays">Contracts expired or expiring within 30 or 60 days; 0 is off.</param>
public sealed record StaffListFilter(
    StaffEmploymentFilter Employment = StaffEmploymentFilter.Working,
    bool MissingOnly = false,
    int ExpiringDays = 0)
{
    /// <summary>Returns the query string that names the filters, with its <c>?</c>; empty for the defaults.</summary>
    public string ToQueryString()
    {
        string work = this.Employment == StaffEmploymentFilter.Left ? "&work=left"
            : this.Employment == StaffEmploymentFilter.All ? "&work=all"
            : string.Empty;
        string missing = this.MissingOnly ? "&missing=1" : string.Empty;
        string contract = this.ExpiringDays switch { 30 => "&contract=30", 60 => "&contract=60", _ => string.Empty };
        string query = work + missing + contract;
        return query.Length == 0 ? string.Empty : "?" + query[1..];
    }

    /// <summary>Reads the filters of an address; anything unknown is the default.</summary>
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

        foreach (string pair in beforeFragment[(start + 1)..].Split('&'))
        {
            filter = pair switch
            {
                "work=left" => filter with { Employment = StaffEmploymentFilter.Left },
                "work=all" => filter with { Employment = StaffEmploymentFilter.All },
                "missing=1" => filter with { MissingOnly = true },
                "contract=30" => filter with { ExpiringDays = 30 },
                "contract=60" => filter with { ExpiringDays = 60 },
                _ => filter,
            };
        }

        return filter;
    }
}
