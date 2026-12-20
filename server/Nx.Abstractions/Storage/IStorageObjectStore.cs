// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
    /// Whether any chat message of <paramref name="organizationId"/> references <paramref name="objectId"/> as its attachment.
    /// A referenced object that is sent again (even into its own room) must be cloned so every message owns its own row.
    /// </summary>
    Task<bool> IsObjectReferencedByMessageAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        CancellationToken ct = default);

    /// <summary>
    /// Whether <paramref name="senderId"/> already has a message with <paramref name="clientMessageId"/> in <paramref name="organizationId"/>
    /// (the append dedupe key). A retry of such a send must not clone or otherwise write anything.
    /// </summary>
    Task<bool> IsClientMessageAlreadySentAsync(
        OrganizationId organizationId,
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
    /// Deletes the object row only while it is still pending and older than <paramref name="createdBeforeUtc"/>; committed or younger rows
    /// are never deleted. The sweeper claims the row first and deletes the stored object only for rows this call removed.
    /// </summary>
    Task<bool> DeleteExpiredPendingObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        System.DateTimeOffset createdBeforeUtc,
        CancellationToken ct = default);

    /// <summary>Lists objects of <paramref name="organizationId"/> queued for deletion whose next attempt is due at <paramref name="nowUtc"/>.</summary>
    Task<IReadOnlyList<PendingObjectDeletion>> ListObjectsPendingDeletionAsync(
        OrganizationId organizationId,
        System.DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default)
        => throw new System.NotSupportedException("This store does not implement the retention delete queue.");

    /// <summary>Removes the row of a queued object; call only after the stored object was confirmed deleted. Returns whether a row was removed.</summary>
    Task<bool> CompleteObjectDeletionAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        CancellationToken ct = default)
        => throw new System.NotSupportedException("This store does not implement the retention delete queue.");

    /// <summary>Records a failed deletion attempt and schedules the next one at <paramref name="nextAttemptUtc"/>.</summary>
    Task RecordObjectDeletionFailureAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        System.DateTimeOffset nextAttemptUtc,
        CancellationToken ct = default)
        => throw new System.NotSupportedException("This store does not implement the retention delete queue.");
}
