// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.DataSubjects;

/// <summary>Organization-scoped persistence port for the data-subject request queue (every call runs in an organization session under forced RLS).</summary>
public interface IDataSubjectStore
{
    /// <summary>Reads existence, erased flag and last-active-owner state of a member.</summary>
    Task<DataSubjectSubjectState> GetMemberStateAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Reads existence and erased flag of a customer contact.</summary>
    Task<DataSubjectSubjectState> GetContactStateAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);

    /// <summary>Returns true when the member row carries <c>erased_at</c>.</summary>
    Task<bool> IsMemberErasedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Returns the organization-level legal hold flag.</summary>
    Task<bool> IsOrganizationOnLegalHoldAsync(OrganizationId organizationId, CancellationToken ct = default);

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
}
