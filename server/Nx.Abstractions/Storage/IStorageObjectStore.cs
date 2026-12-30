// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Storage;

/// <summary>An object queued for deletion with the number of failed deletion attempts so far (drives the retry backoff).</summary>
/// <param name="Id">Storage object id.</param>
/// <param name="ObjectKey">Server-generated object key (never logged).</param>
/// <param name="Attempts">Failed deletion attempts so far.</param>
/// <param name="BlobShared">Whether another row that is not queued for deletion references the same object key (the blob must then be kept).</param>
public sealed record PendingObjectDeletion(StorageObjectId Id, string ObjectKey, int Attempts, bool BlobShared);

/// <summary>A queued object and when its next deletion attempt is due.</summary>
/// <param name="Id">Id of a queued object.</param>
/// <param name="NextAttemptUtc">When the next deletion attempt of that object is due.</param>
public readonly record struct ObjectDeletionRetry(StorageObjectId Id, System.DateTimeOffset NextAttemptUtc);

/// <summary>A storage object a send carries, with what the messages of its organization already say about it.</summary>
/// <param name="Record">The object's metadata row.</param>
/// <param name="AlreadySent">
/// Whether the sender already has a message with this client message id (the append dedupe key). A retry of such a send must not
/// clone or otherwise write anything.
/// </param>
/// <param name="ReferencedByMessage">
/// Whether any chat message references the object as its attachment. A referenced object that is sent again (even into its own room)
/// must be cloned so every message owns its own row.
/// </param>
public sealed record AttachmentSendFacts(StorageObjectRecord Record, bool AlreadySent, bool ReferencedByMessage);

/// <summary>
/// Organization-isolated persistence port for tracked S3 storage object metadata.
/// </summary>
public interface IStorageObjectStore
{
    /// <summary>Inserts a pending storage object metadata row inside <paramref name="organizationId"/>.</summary>
    Task CreatePendingObjectAsync(
        OrganizationId organizationId,
        StorageObjectRecord record,
        CancellationToken ct = default);

    /// <summary>Loads a storage object metadata row scoped by <paramref name="organizationId"/>.</summary>
    Task<StorageObjectRecord?> GetObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        CancellationToken ct = default);

    /// <summary>Marks a pending storage object as committed inside <paramref name="organizationId"/>.</summary>
    Task<bool> CommitObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId uploaderId,
        System.DateTimeOffset committedAtUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Clones a committed chat attachment row into <paramref name="destinationRoomId"/> under <paramref name="cloneObjectId"/>
    /// (same object key and metadata, uploader <paramref name="uploaderId"/>, status committed). Returns <see langword="false"/> when the source is
    /// missing, in another organization, not committed or not a chat attachment, or when <paramref name="cloneObjectId"/> already exists.
    /// </summary>
    Task<bool> CloneCommittedObjectAsync(
        OrganizationId organizationId,
        StorageObjectId sourceObjectId,
        StorageObjectId cloneObjectId,
        RoomId destinationRoomId,
        MemberId uploaderId,
        System.DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// What a send that carries <paramref name="objectId"/> has to know about it, in one read; <see langword="null"/> when
    /// <paramref name="organizationId"/> has no such object.
    /// </summary>
    Task<AttachmentSendFacts?> GetAttachmentSendFactsAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId senderId,
        System.Guid clientMessageId,
        CancellationToken ct = default);

    /// <summary>Lists every organization identifier (global registry read; used only by the pending-object sweep).</summary>
    Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default);

    /// <summary>Lists pending objects of <paramref name="organizationId"/> created before <paramref name="createdBeforeUtc"/>.</summary>
    Task<IReadOnlyList<PendingObjectRef>> ListExpiredPendingObjectsAsync(
        OrganizationId organizationId,
        System.DateTimeOffset createdBeforeUtc,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes only the listed rows that are still pending and older than <paramref name="createdBeforeUtc"/>; committed or younger rows
    /// are never deleted. Returns the ids this call actually removed; the sweeper deletes the stored object only for those.
    /// </summary>
    Task<IReadOnlyList<StorageObjectId>> DeleteExpiredPendingObjectsAsync(
        OrganizationId organizationId,
        IReadOnlyList<StorageObjectId> objectIds,
        System.DateTimeOffset createdBeforeUtc,
        CancellationToken ct = default);

    /// <summary>Lists objects of <paramref name="organizationId"/> queued for deletion whose next attempt is due at <paramref name="nowUtc"/>.</summary>
    Task<IReadOnlyList<PendingObjectDeletion>> ListObjectsPendingDeletionAsync(
        OrganizationId organizationId,
        System.DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Removes the rows of queued objects whose stored object was confirmed deleted; returns the number of rows removed.
    /// Ids not queued or in another organization are ignored.
    /// </summary>
    Task<int> CompleteObjectDeletionsAsync(
        OrganizationId organizationId,
        IReadOnlyList<StorageObjectId> objectIds,
        CancellationToken ct = default);

    /// <summary>
    /// Queues for deletion up to <paramref name="limit"/> uploads of staff files that were never completed and are older
    /// than <paramref name="createdBeforeUtc"/>. They do not wait for the purge: no legal hold protects a scan nobody filed.
    /// </summary>
    Task QueueAbandonedStaffUploadsAsync(
        OrganizationId organizationId,
        System.DateTimeOffset createdBeforeUtc,
        System.DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default);

    /// <summary>Queued abandoned uploads of staff files, whatever their next attempt and the legal hold.</summary>
    Task<IReadOnlyList<PendingObjectRef>> ListAbandonedStaffDeletionsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Records one failed attempt per queued object and schedules each next attempt at its own time.</summary>
    Task RecordObjectDeletionFailuresAsync(
        OrganizationId organizationId,
        IReadOnlyList<ObjectDeletionRetry> retries,
        CancellationToken ct = default);
}
