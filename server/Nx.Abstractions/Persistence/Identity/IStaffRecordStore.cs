// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Storage of staff records. A write runs its decision inside one transaction that holds the linked member and then the
/// record, so that what was decided is what is written.
/// </summary>
public interface IStaffRecordStore
{
    /// <summary>Reads one record with its rows and, as of <paramref name="today"/>, the required fields it lacks.</summary>
    Task<StaffRecordAggregate?> ReadAsync(OrganizationId organizationId, Guid recordId, DateOnly today, CancellationToken ct = default);

    /// <summary>Lists one page of people, records and the accounts without one, by name.</summary>
    Task<PeoplePage> ListPeopleAsync(OrganizationId organizationId, PeopleFilter filter, CancellationToken ct = default);

    /// <summary>
    /// Names the record of an account, or inserts <paramref name="recordId"/> joined to it under the account's display name,
    /// with <paramref name="audit"/>. <see cref="OpStatus.NotFound"/> for an erased or unknown account,
    /// <see cref="OpStatus.Conflict"/> when the id is taken by another record.
    /// </summary>
    Task<(OpStatus Status, Guid RecordId)> EnsureAsync(
        OrganizationId organizationId,
        Guid accountMemberId,
        Guid recordId,
        AuditLogEntry audit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Creates <paramref name="member"/> with its roles and joins it to the record, in one transaction that takes the
    /// permission lock first. <see cref="OpStatus.NotFound"/> for no record, <see cref="OpStatus.Conflict"/> for a record
    /// with an account or a taken e-mail, <see cref="OpStatus.Stale"/> for another version; null when the role catalog
    /// is no longer the one of <paramref name="decidedOn"/>.
    /// </summary>
    Task<OpStatus?> GiveSignInAsync(
        OrganizationId organizationId,
        Guid recordId,
        long expectedVersion,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry memberAudit,
        AuditLogEntry recordAudit,
        RoleCatalogStamp decidedOn,
        CancellationToken ct = default);

    /// <summary>
    /// Holds the accounts of two records and then both, in id order, and writes what <paramref name="decide"/> says of
    /// them. <see cref="OpStatus.NotFound"/> and <see cref="OpStatus.Stale"/> come without asking it.
    /// </summary>
    Task<OpStatus> MergeAsync(
        OrganizationId organizationId,
        (Guid RecordId, long Version) first,
        (Guid RecordId, long Version) second,
        Func<StaffMergeCandidate, StaffMergeCandidate, StaffMergeDecision> decide,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Inserts a record and its audit row. An id that exists already changes nothing: <see cref="OpStatus.Ok"/> with the
    /// same name and e-mail, else <see cref="OpStatus.Conflict"/>.
    /// </summary>
    Task<OpStatus> CreateAsync(OrganizationId organizationId, StaffRecord record, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default);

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

    /// <summary>Reads the retention term in months; <c>0</c> is not set.</summary>
    Task<int> GetRetentionMonthsAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Sets or unsets the retention term, auditing the change from what it was.</summary>
    Task SetRetentionMonthsAsync(OrganizationId organizationId, int months, Func<int, AuditLogEntry> audit, CancellationToken ct = default);
}
