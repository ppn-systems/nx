// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Retention;

/// <summary>An organization and whether it is under legal hold.</summary>
public readonly record struct OrganizationRetentionState(OrganizationId OrganizationId, bool LegalHold);

/// <summary>A room whose members have all cleared history beyond the purge watermark.</summary>
public readonly record struct ClearedHistoryRoom(RoomId RoomId, long ErasableUpToSeq, long PurgedBelowSeq);

/// <summary>Counts returned by one tombstone batch.</summary>
public readonly record struct TombstoneBatchResult(int MessagesTombstoned, int ObjectsQueued);

/// <summary>The files a sweep looks for among those stored lately.</summary>
public enum UnheldFileKind
{
    /// <summary>A chat file that no message, outbound message or quick reply holds.</summary>
    ChatAttachment,

    /// <summary>
    /// A copy of a customer's media that no message or contact picture holds and no unprocessed inbound event, dead-lettered or
    /// not, names.
    /// </summary>
    CustomerMedia,
}

/// <summary>
/// Organization-isolated persistence port for the retention purge job. Every method runs in one organization session
/// (forced RLS); only <see cref="ListOrganizationRetentionStateAsync"/> reads the global organization registry.
/// </summary>
public interface IRetentionStore
{
    /// <summary>
    /// Deletes up to <paramref name="limit"/> announcements that ended or were withdrawn before <paramref name="endedBefore"/>,
    /// with their receipts and push rows; returns the number deleted.
    /// </summary>
    Task<int> PurgeAnnouncementsAsync(OrganizationId organizationId, DateTimeOffset endedBefore, int limit, CancellationToken ct = default);

    /// <summary>
    /// Deletes up to <paramref name="limit"/> connector commands, in any state, that expired before <paramref name="expiredBefore"/>,
    /// oldest first, skipping rows locked by another transaction; returns the number deleted.
    /// </summary>
    Task<int> PurgeConnectorCommandsAsync(OrganizationId organizationId, DateTimeOffset expiredBefore, int limit, CancellationToken ct = default);

    /// <summary>
    /// Deletes up to <paramref name="limit"/> rows of the ledger of poll acts asked for before <paramref name="createdBefore"/>,
    /// oldest first, skipping rows locked by another transaction; returns the number deleted.
    /// </summary>
    Task<int> PurgePollActionsAsync(OrganizationId organizationId, DateTimeOffset createdBefore, int limit, CancellationToken ct = default);

    /// <summary>
    /// Deletes up to <paramref name="limit"/> push registrations invalidated before <paramref name="invalidatedBefore"/>, skipping rows
    /// locked by another transaction; an active registration is never deleted. Returns the number deleted.
    /// </summary>
    Task<int> PurgeInvalidatedPushDevicesAsync(OrganizationId organizationId, DateTimeOffset invalidatedBefore, int limit, CancellationToken ct = default);

    /// <summary>
    /// Empties the provider user id of up to <paramref name="limit"/> friend calls, in any final state, asked for before
    /// <paramref name="createdBefore"/>; the rows stay. Returns the number emptied.
    /// </summary>
    Task<int> ForgetFriendRequestPeopleAsync(OrganizationId organizationId, DateTimeOffset createdBefore, int limit, CancellationToken ct = default);

    /// <summary>
    /// Deletes up to <paramref name="limit"/> changes of conversation markers still waiting for a connector that were asked
    /// for before <paramref name="createdBefore"/>; returns the number deleted.
    /// </summary>
    Task<int> PurgeMarkerPushesAsync(OrganizationId organizationId, DateTimeOffset createdBefore, int limit, CancellationToken ct = default);

    /// <summary>Lists every organization with its legal-hold flag (global registry read: ids and the flag only).</summary>
    Task<IReadOnlyList<OrganizationRetentionState>> ListOrganizationRetentionStateAsync(CancellationToken ct = default);

    /// <summary>
    /// Tombstones up to <paramref name="limit"/> messages whose <c>expires_at</c> is at or before <paramref name="expiredBefore"/>,
    /// deletes their mention rows and queues their now-unreferenced chat attachment objects for deletion at <paramref name="now"/>.
    /// </summary>
    Task<TombstoneBatchResult> TombstoneExpiredMessagesAsync(
        OrganizationId organizationId,
        DateTimeOffset expiredBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Promotes up to <paramref name="limit"/> due <c>Recalled</c> chat-attachment objects (recalled at or before <paramref name="recalledBefore"/>,
    /// not under legal hold, no longer referenced) to the delete queue at <paramref name="now"/>; returns the number promoted.
    /// </summary>
    Task<int> QueueRecalledAttachmentsAsync(
        OrganizationId organizationId,
        DateTimeOffset recalledBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists up to <paramref name="limit"/> rooms whose minimum member watermark is above the purge watermark.</summary>
    Task<IReadOnlyList<ClearedHistoryRoom>> ListClearedHistoryRoomsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default);

    /// <summary>Tombstones up to <paramref name="limit"/> messages of a room with <c>seq</c> in (<paramref name="fromExclusive"/>, <paramref name="toInclusive"/>].</summary>
    Task<TombstoneBatchResult> TombstoneClearedMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long fromExclusive,
        long toInclusive,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default);

    /// <summary>Raises the room purge watermark (never lowers it).</summary>
    Task AdvanceRoomPurgeWatermarkAsync(OrganizationId organizationId, RoomId roomId, long newValue, CancellationToken ct = default);

    /// <summary>Deletes up to <paramref name="limit"/> audit rows through the audited SECURITY DEFINER function; returns the number deleted.</summary>
    Task<int> PurgeAuditLogAsync(
        OrganizationId organizationId,
        DateTimeOffset signInCutoff,
        DateTimeOffset auditCutoff,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes up to <paramref name="limit"/> ended waits and up to as many message counters older than <paramref name="cutoff"/>;
    /// returns the number deleted.
    /// </summary>
    Task<int> PurgeCareFiguresAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default);

    /// <summary>
    /// Queues for physical deletion up to <paramref name="limit"/> avatars, covers, room pictures and organization logos committed
    /// before <paramref name="committedBefore"/> that no member, room or organization holds; returns the number queued.
    /// </summary>
    Task<int> QueueUnusedProfilePicturesAsync(
        OrganizationId organizationId,
        DateTimeOffset committedBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Queues for physical deletion up to <paramref name="limit"/> files of <paramref name="kind"/> committed from
    /// <paramref name="committedFrom"/> and before <paramref name="committedBefore"/> that nothing holds; returns the number queued.
    /// </summary>
    Task<int> QueueUnheldFilesAsync(
        OrganizationId organizationId,
        UnheldFileKind kind,
        DateTimeOffset committedFrom,
        DateTimeOffset committedBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default);

    /// <summary>Deletes up to <paramref name="limit"/> revoked or absolutely expired device sessions older than <paramref name="cutoff"/>.</summary>
    Task<int> PurgeDeviceSessionsAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default);

    /// <summary>
    /// Deletes up to <paramref name="limit"/> push outbox rows due before <paramref name="cutoff"/>, oldest first, skipping rows being
    /// sent or locked by another transaction; returns the number deleted.
    /// </summary>
    Task<int> PurgeNotificationOutboxAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default);
}
