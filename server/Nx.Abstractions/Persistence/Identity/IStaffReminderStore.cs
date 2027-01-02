// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>The reminders of staff records: what is due on their dates, and what of it was hidden.</summary>
public interface IStaffReminderStore
{
    /// <summary>Counts what is due on <paramref name="today"/>.</summary>
    Task<StaffReminderCounts> CountRemindersAsync(OrganizationId organizationId, DateOnly today, CancellationToken ct = default);

    /// <summary>Lists one page of what is due, the earliest due date first.</summary>
    Task<StaffReminderPage> ListRemindersAsync(OrganizationId organizationId, StaffReminderFilter filter, CancellationToken ct = default);

    /// <summary>
    /// Holds the record, reads the reminder of <paramref name="kind"/> as it is due on <paramref name="today"/> (null when
    /// none is) and writes what <paramref name="decide"/> says. <see cref="OpStatus.NotFound"/> comes without asking it.
    /// </summary>
    Task<OpStatus> ChangeReminderAsync(
        OrganizationId organizationId,
        Guid recordId,
        StaffReminderKind kind,
        DateOnly today,
        Func<StaffReminderRow?, StaffReminderDecision> decide,
        CancellationToken ct = default);
}
