// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Persistence.DataSubjects;

/// <summary>Organization-scoped persistence port for the data-subject request queue lifecycle: insert, read, claim, save, complete and export-object bookkeeping (every call runs in an organization session under forced RLS).</summary>
public interface IDataSubjectRequestStore
{
    /// <summary>
    /// Inserts the request (and, in the same transaction, the optional audit row). When an active request of the same kind and subject
    /// exists (queued or running) nothing is inserted, the audit is skipped and the existing request id is returned with <c>Created = false</c>.
    /// </summary>
    Task<(Guid RequestId, bool Created)> InsertAsync(DataSubjectRequest request, AuditLogEntry? audit, CancellationToken ct = default);

    /// <summary>Returns one request, or null.</summary>
    Task<DataSubjectRequest?> GetAsync(OrganizationId organizationId, Guid requestId, CancellationToken ct = default);

    /// <summary>Keyset page ordered by <c>(requested_at DESC, id DESC)</c>; <paramref name="beforeRequestId"/> empty means the first page.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListAsync(OrganizationId organizationId, int limit, Guid beforeRequestId, CancellationToken ct = default);

    /// <summary>
    /// Claims one due request (queued and due, or running with an expired lease) in one statement: status running, lease set,
    /// attempts incremented. Returns null when none is due.
    /// </summary>
    Task<DataSubjectRequest?> ClaimNextAsync(OrganizationId organizationId, DateTimeOffset nowUtc, DateTimeOffset leaseUntil, CancellationToken ct = default);

    /// <summary>
    /// Persists the mutable columns of <paramref name="request"/> (status, phase, attempts, next attempt, lease, completion, expiry,
    /// result object and size, failure code, message count) with an optional audit row in the same transaction.
    /// The audit is written only when the status actually changes; returns true when it did (false also when the request does not exist).
    /// </summary>
    Task<bool> SaveAsync(DataSubjectRequest request, AuditLogEntry? audit, CancellationToken ct = default);

    /// <summary>
    /// In one transaction: commits the export object, saves the completed request and writes the audit row (only when the status changes).
    /// Returns true when the status changed.
    /// </summary>
    Task<bool> CompleteExportAsync(DataSubjectRequest completed, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Nulls the raw provider user id of the organization's group-sender erasures completed at or before
    /// <paramref name="completedUpToUtc"/> (the end of <c>DataSubjectPolicy.ReplayIdentifierRetention</c>).
    /// </summary>
    Task ClearReplayIdentifiersAsync(OrganizationId organizationId, DateTimeOffset completedUpToUtc, CancellationToken ct = default);

    /// <summary>Lists completed exports whose <c>expires_at</c> has passed.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListExpiredExportsAsync(OrganizationId organizationId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default);

    /// <summary>Idempotently inserts (or resets to pending) the export's <c>storage_object</c> row before the PUT.</summary>
    Task EnsureExportObjectAsync(StorageObjectRecord pending, CancellationToken ct = default);

    /// <summary>Queues a storage object for physical deletion (<c>PendingDelete</c>); idempotent, returns true when a row was queued or already queued.</summary>
    Task<bool> QueueObjectDeletionAsync(OrganizationId organizationId, StorageObjectId objectId, DateTimeOffset nowUtc, CancellationToken ct = default);
}
