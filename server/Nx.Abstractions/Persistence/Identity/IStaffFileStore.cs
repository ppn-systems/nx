// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>Persistence of the files of staff records. Every call runs inside one organization.</summary>
public interface IStaffFileStore
{
    /// <summary>The files of a record, newest first; <see langword="null"/> when there is no such record.</summary>
    Task<IReadOnlyList<StaffFileRow>?> ListAsync(OrganizationId organizationId, Guid recordId, CancellationToken ct = default);

    /// <summary>How many files a record has; <see langword="null"/> when there is no such record.</summary>
    Task<int?> CountAsync(OrganizationId organizationId, Guid recordId, CancellationToken ct = default);

    /// <summary>The file that holds an object, or <see langword="null"/>.</summary>
    Task<StaffRecordFile?> FindByObjectAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default);

    /// <summary>A file whose object is committed, or <see langword="null"/>.</summary>
    Task<StaffRecordFile?> FindAsync(OrganizationId organizationId, Guid fileId, CancellationToken ct = default);

    /// <summary>
    /// In one transaction under the record's lock: commits the object, inserts the file and writes the audit row. When the
    /// object is a file already, the same member gets that file's id and nothing is written. <see cref="OpStatus.NotFound"/>:
    /// no such record or pending object; <see cref="OpStatus.Invalid"/>: the record is full or the link is not of this record.
    /// </summary>
    Task<(OpStatus Status, Guid FileId)> AddAsync(
        OrganizationId organizationId,
        StaffRecordFile file,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>Writes the audit row of an opening or download when file and committed object are still there.</summary>
    Task<OpStatus> RecordAccessAsync(OrganizationId organizationId, Guid fileId, AuditLogEntry audit, CancellationToken ct = default);

    /// <summary>
    /// Changes name, kind and link of the version the caller read; nothing changed writes nothing.
    /// </summary>
    Task<OpStatus> ChangeAsync(
        OrganizationId organizationId,
        Guid fileId,
        long expectedVersion,
        StaffFileDetails details,
        Func<StaffRecordFile, AuditLogEntry> audit,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes the file and queues its object for deletion; <see cref="OpStatus.Conflict"/> under legal hold.
    /// </summary>
    Task<OpStatus> DeleteAsync(
        OrganizationId organizationId,
        Guid fileId,
        Func<StaffRecordFile, AuditLogEntry> audit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
