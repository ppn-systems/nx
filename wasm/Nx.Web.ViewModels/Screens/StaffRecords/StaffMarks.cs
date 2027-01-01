// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>What needs attention on one row of the list. Who has left has no mark for a contract.</summary>
public readonly record struct StaffMarks(bool Missing, bool Expiring, bool Expired, bool Left)
{
    /// <summary>A contract is "expiring" within this many days, the widest choice of the filter.</summary>
    public const int ExpiringDays = 60;

    /// <summary>Returns the marks of <paramref name="row"/> on <paramref name="today"/> (<c>yyyymmdd</c>).</summary>
    public static StaffMarks Of(PersonRow row, int today)
    {
        ArgumentNullException.ThrowIfNull(row);
        bool left = HasLeft(row.LeavingDate, today);
        bool dated = !left && row.ContractExpiry != 0 && StaffDates.Read(today) is not null;
        bool expired = dated && row.ContractExpiry < today;
        bool expiring = dated && !expired && row.ContractExpiry <= StaffDates.Wire(StaffDates.Read(today)!.Value.AddDays(ExpiringDays));
        return new StaffMarks(row.Missing != StaffMissingFields.None, expiring, expired, left);
    }

    /// <summary>Returns whether a leaving date has passed on <paramref name="today"/>.</summary>
    public static bool HasLeft(int leavingDate, int today) => leavingDate != 0 && leavingDate <= today;
}
