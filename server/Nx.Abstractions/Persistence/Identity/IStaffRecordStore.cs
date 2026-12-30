// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Storage of staff records. A write runs its decision inside one transaction that holds the linked member and then the
/// record, so that what was decided is what is written.
/// </summary>
public interface IStaffRecordStore
{
    /// <summary>Lists one page by name.</summary>
    Task<StaffListPage> ListAsync(OrganizationId organizationId, StaffListFilter filter, CancellationToken ct = default);

    /// <summary>Reads one record with its rows and, as of <paramref name="today"/>, the required fields it lacks.</summary>
    Task<StaffRecordAggregate?> ReadAsync(OrganizationId organizationId, Guid recordId, DateOnly today, CancellationToken ct = default);

    /// <summary>Returns the accounts among <paramref name="accountMemberIds"/> that have a record.</summary>
    Task<IReadOnlyList<StaffAccountLink>> FindByAccountsAsync(OrganizationId organizationId, Guid[] accountMemberIds, CancellationToken ct = default);

    /// <summary>Inserts a record and its audit row; an id that exists already changes nothing.</summary>
    Task CreateAsync(OrganizationId organizationId, StaffRecord record, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Writes one record at <paramref name="expectedVersion"/>. Answers <see cref="OpStatus.NotFound"/> or
    /// <see cref="OpStatus.Stale"/> without asking <paramref name="decide"/>; <see cref="OpStatus.NotFound"/> when a new
    /// link or manager names nothing, and <see cref="OpStatus.Conflict"/> when a code, account or year is taken.
    /// </summary>
    Task<OpStatus> WriteAsync(
        OrganizationId organizationId,
        Guid recordId,
        long expectedVersion,
        Func<StaffRecordAggregate, StaffWriteDecision> decide,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes one record with its rows and files and takes it off every record that names it as manager. The decision is
    /// given the kinds of the files that go with the record; a refusal leaves everything as it was.
    /// </summary>
    Task<OpStatus> DeleteAsync(
        OrganizationId organizationId,
        Guid recordId,
        long expectedVersion,
        Func<StaffRecordAggregate, IReadOnlyList<StaffFileKind>, StaffAuditDecision> decide,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Reads a record and writes the audit row the decision gives, both committed before this returns. The record comes back
    /// only with <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<(OpStatus Status, StaffRecordAggregate? Record)> OpenAsync(
        OrganizationId organizationId,
        Guid recordId,
        Func<StaffRecordAggregate, StaffAuditDecision> decide,
        CancellationToken ct = default);

    /// <summary>Reads the retention term in months; <c>0</c> is not set.</summary>
    Task<int> GetRetentionMonthsAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Sets or unsets the retention term, auditing the change from what it was.</summary>
    Task SetRetentionMonthsAsync(OrganizationId organizationId, int months, Func<int, AuditLogEntry> audit, CancellationToken ct = default);
}
