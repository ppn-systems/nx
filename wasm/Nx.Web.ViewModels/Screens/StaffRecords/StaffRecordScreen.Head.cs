// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

// What the head of a person's page says beside the name.
public sealed partial class StaffRecordScreen
{
    /// <summary>A contract that ends within so many days is named as soon over.</summary>
    public const int ContractWarningDays = 60;

    /// <summary>
    /// Returns the day the newest contract ends, as <c>yyyymmdd</c>; 0 when there is no contract or it has no end.
    /// An annex names no end of its own.
    /// </summary>
    public static int ContractEnd(StaffRecordSnapshot record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return record.Contracts.Where(static c => c.ContractRowId == Guid.Empty)
            .OrderByDescending(static c => c.SigningDate)
            .FirstOrDefault()?.Expiry ?? 0;
    }

    /// <summary>
    /// Returns the days left until the contract ends, below 0 once it is over; null when no end is near, there is none or
    /// the person has left.
    /// </summary>
    public int? ContractDaysLeft()
    {
        if (this.Record is not { } record || StaffDates.Read(ContractEnd(record)) is not { } end
            || StaffDates.Read(StaffDates.Today(_time)) is not { } today || StaffMarks.HasLeft(record.Leaving.Date, StaffDates.Today(_time)))
        {
            return null;
        }

        int days = end.DayNumber - today.DayNumber;
        return days <= ContractWarningDays ? days : null;
    }
}
