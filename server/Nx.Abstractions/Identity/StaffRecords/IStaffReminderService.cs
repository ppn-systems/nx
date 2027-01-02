// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Identity.StaffRecords;

/// <summary>What is due on the staff records of the caller's organization.</summary>
public interface IStaffReminderService
{
    /// <summary>Counts what is due, with the server's date.</summary>
    Task<(OpStatus Status, DateOnly Today, StaffReminderCounts? Counts)> CountRemindersAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Lists one page of what is due, with the day each would come back if this caller hid it.</summary>
    Task<StaffReminderListOutcome> ListRemindersAsync(RequestContext context, StaffReminderQuery query, CancellationToken ct = default);

    /// <summary>Hides one reminder, seen with <paramref name="dueDate"/> (<c>yyyymmdd</c>), or shows it again.</summary>
    Task<OpStatus> SetReminderHiddenAsync(
        RequestContext context,
        Guid recordId,
        StaffReminderKind kind,
        int dueDate,
        bool hidden,
        CancellationToken ct = default);
}
