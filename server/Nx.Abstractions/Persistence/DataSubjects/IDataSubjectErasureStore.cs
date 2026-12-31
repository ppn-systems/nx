// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Abstractions.Persistence.DataSubjects;

/// <summary>
/// Result of phase 1. <c>Refused</c> means the member is the last active owner without an expiry and nothing was written;
/// otherwise <c>RevokedSessions</c> holds the sessions revoked by this call.
/// </summary>
public readonly record struct DataSubjectMemberScrub(bool Refused, IReadOnlyList<DeviceSessionId> RevokedSessions);

/// <summary>Organization-scoped write port for the data-subject erasure phases (each call is one transaction and idempotent).</summary>
public interface IDataSubjectErasureStore
{
    /// <summary>
    /// Phase 1: scrubs the member's profile PII, disables the account, removes role assignments, revokes every device session,
    /// clears token lookups and push devices. Returns the identifiers of sessions revoked by this call (for live disconnects).
    /// Refused, in the same transaction and before any write, when the organization would keep no permanent owner.
    /// Where the member's staff record has a leaving date, its CVs go too, each with the audit row
    /// <paramref name="staffFileDeleted"/> gives for the record and the file.
    /// </summary>
    Task<DataSubjectMemberScrub> ScrubMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        byte revokeReason,
        Func<Guid, Guid, AuditLogEntry> staffFileDeleted,
        CancellationToken ct = default);

    /// <summary>Phase 2: deletes up to <paramref name="limit"/> relation rows (friendships, requests, invitations, labels, notification outbox, reactions, poll votes); returns the number deleted.</summary>
    Task<int> DeleteMemberRelationsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default);

    /// <summary>
    /// Phase 2: deletes up to <paramref name="limit"/> personal quick replies of the member and queues the attachments nothing
    /// else refers to; returns the number of replies deleted.
    /// </summary>
    Task<int> DeleteMemberQuickRepliesBatchAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default);

    /// <summary>
    /// Phase 2: the member's own pipelines of deals become shared ones nobody but managers may use, with their names kept, so
    /// that no customer is lost; the member leaves every other pipeline.
    /// </summary>
    Task ReleaseMemberDealPipelinesAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Phase 2: removes up to <paramref name="limit"/> organization unit assignments of the member; returns the number removed.
    /// Room memberships and messages are never touched (history and sequence accounting stay intact).
    /// </summary>
    Task<int> RemoveMemberOrganizationUnitAssignmentsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default);

    /// <summary>Phase 3: queues the member's avatar and cover objects (never chat attachments) for deletion; returns the number queued.</summary>
    Task<int> QueueMemberProfileObjectsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Phase 1: scrubs the contact (and contacts merged into it), replaces channel identities' provider ids and queues avatar objects.</summary>
    Task ScrubContactAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Phase 2: blanks up to <paramref name="limit"/> inbound (customer-authored) messages and queues their media objects; returns the number blanked.</summary>
    Task<int> BlankInboundMessagesBatchAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default);

    /// <summary>
    /// Anonymises up to <paramref name="limit"/> group messages of the provider user on the channel account: the provider id becomes
    /// <paramref name="pseudonym"/> and the display name is removed; bodies and attachments are kept. Returns the rows changed.
    /// </summary>
    Task<int> AnonymiseGroupSenderBatchAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, string pseudonym, int limit, CancellationToken ct = default);

    /// <summary>
    /// Rewrites up to <paramref name="limit"/> outbound @mention rows that address the provider user in group conversations of the channel account:
    /// the provider id becomes <paramref name="pseudonym"/> (the same token as <see cref="AnonymiseGroupSenderBatchAsync"/>); offsets are kept.
    /// Returns the rows changed.
    /// </summary>
    Task<int> AnonymiseGroupMentionBatchAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, string pseudonym, int limit, CancellationToken ct);
}
