// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;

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

    // ---- Export reads (organization session, every statement carries organization_id) ----

    /// <summary>Reads the exported profile of a member, or null when the member does not exist.</summary>
    Task<DataSubjectExportProfile?> GetExportProfileAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's room memberships.</summary>
    Task<IReadOnlyList<DataSubjectExportMembership>> ListExportMembershipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Keyset page of authored messages ordered by <c>(created_at, id)</c>, strictly after the given position (recalled and expired rows included).</summary>
    Task<IReadOnlyList<DataSubjectExportMessage>> ListExportMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists attachment metadata (uploaded by the member or attached to a message they authored).</summary>
    Task<IReadOnlyList<DataSubjectExportAttachment>> ListExportAttachmentsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists audit rows where the member is actor or target.</summary>
    Task<IReadOnlyList<DataSubjectExportAuditEvent>> ListExportAuditEventsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's privacy-notice acknowledgements.</summary>
    Task<IReadOnlyList<DataSubjectExportAck>> ListExportAcknowledgementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's device sessions (no token hashes).</summary>
    Task<IReadOnlyList<DataSubjectExportSession>> ListExportSessionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    // ---- Export object and expiry ----

    /// <summary>Idempotently inserts (or resets to pending) the export's <c>storage_object</c> row before the PUT.</summary>
    Task EnsureExportObjectAsync(StorageObjectRecord pending, CancellationToken ct = default);

    /// <summary>
    /// In one transaction: commits the export object, saves the completed request and writes the audit row (only when the status changes).
    /// Returns true when the status changed.
    /// </summary>
    Task<bool> CompleteExportAsync(DataSubjectRequest completed, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Lists completed exports whose <c>expires_at</c> has passed.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListExpiredExportsAsync(OrganizationId organizationId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default);

    /// <summary>Queues a storage object for physical deletion (<c>PendingDelete</c>); idempotent, returns true when a row was queued or already queued.</summary>
    Task<bool> QueueObjectDeletionAsync(OrganizationId organizationId, StorageObjectId objectId, DateTimeOffset nowUtc, CancellationToken ct = default);

    // ---- Member erasure phases (each one transaction, idempotent) ----

    /// <summary>
    /// Phase 1: scrubs the member's profile PII, disables the account, removes role assignments, revokes every device session,
    /// clears token lookups and push devices. Returns the identifiers of sessions revoked by this call (for live disconnects).
    /// </summary>
    Task<IReadOnlyList<DeviceSessionId>> ScrubMemberAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, byte revokeReason, CancellationToken ct = default);

    /// <summary>Phase 2: deletes up to <paramref name="limit"/> relation rows (friendships, requests, invitations, labels, notification outbox); returns the number deleted.</summary>
    Task<int> DeleteMemberRelationsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default);

    /// <summary>
    /// Phase 2: removes the member from organization units and rooms (assignments, then room memberships, recounting
    /// <c>member_count</c>), locking the organization unit rows before the room rows. Removes at most about <paramref name="limit"/>
    /// rooms per call; returns the number of memberships removed (assignments plus room memberships). Messages are untouched.
    /// </summary>
    Task<int> RemoveMemberMembershipsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default);

    /// <summary>Phase 3: queues the member's avatar and cover objects (never chat attachments) for deletion; returns the number queued.</summary>
    Task<int> QueueMemberProfileObjectsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    // ---- Contact erasure phases ----

    /// <summary>Phase 1: scrubs the contact (and contacts merged into it), replaces channel identities' provider ids and queues avatar objects.</summary>
    Task ScrubContactAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Phase 2: blanks up to <paramref name="limit"/> inbound (customer-authored) messages and queues their media objects; returns the number blanked.</summary>
    Task<int> BlankInboundMessagesBatchAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default);
}
