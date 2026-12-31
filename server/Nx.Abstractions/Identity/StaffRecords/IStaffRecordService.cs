// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Identity.StaffRecords;

/// <summary>Staff records of the caller's organization, open only to whom the owner grants them.</summary>
public interface IStaffRecordService
{
    /// <summary>Reads one record without its protected values.</summary>
    Task<StaffRecordOutcome> GetAsync(RequestContext context, Guid recordId, CancellationToken ct = default);

    /// <summary>
    /// Creates a record under a client-made id; a second time with the same name and e-mail does nothing, with others is
    /// <see cref="OpStatus.Conflict"/>.
    /// </summary>
    Task<OpStatus> CreateAsync(RequestContext context, Guid recordId, string name, string email, CancellationToken ct = default);

    /// <summary>Lists one page of people.</summary>
    Task<PeopleOutcome> ListPeopleAsync(RequestContext context, PeopleQuery query, CancellationToken ct = default);

    /// <summary>Names the record of an account, making it under <paramref name="recordId"/> when there is none.</summary>
    Task<(OpStatus Status, Guid RecordId)> EnsureAsync(RequestContext context, Guid accountMemberId, Guid recordId, CancellationToken ct = default);

    /// <summary>Makes the account of a person who has a record and joins the two.</summary>
    Task<ProvisionMemberOutcome> GiveSignInAsync(
        RequestContext context,
        Guid recordId,
        long version,
        ProvisionMemberCommand account,
        CancellationToken ct = default);

    /// <summary>Makes one of two records of the same person and names the one that stays.</summary>
    Task<(OpStatus Status, Guid RecordId)> MergeAsync(
        RequestContext context,
        Guid firstRecordId,
        long firstVersion,
        Guid secondRecordId,
        long secondVersion,
        CancellationToken ct = default);

    /// <summary>Applies one write to a record read at <paramref name="version"/>.</summary>
    Task<OpStatus> WriteAsync(RequestContext context, Guid recordId, long version, StaffWriteCommand command, CancellationToken ct = default);

    /// <summary>Opens one protected value and records that it did.</summary>
    Task<StaffRevealOutcome> RevealAsync(RequestContext context, Guid recordId, StaffProtectedField field, CancellationToken ct = default);

    /// <summary>Deletes a record whose term is over or that was made by mistake.</summary>
    Task<OpStatus> DeleteAsync(RequestContext context, Guid recordId, long version, CancellationToken ct = default);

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

    /// <summary>Reads the retention term.</summary>
    Task<(OpStatus Status, int Months)> GetRetentionAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Sets or unsets the retention term.</summary>
    Task<OpStatus> SetRetentionAsync(RequestContext context, int months, CancellationToken ct = default);
}
