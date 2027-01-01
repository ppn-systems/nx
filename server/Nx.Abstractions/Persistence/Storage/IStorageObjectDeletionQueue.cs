// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Persistence.Storage;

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

/// <summary>
/// Organization-isolated persistence port of what removes stored objects: abandoned uploads and the deletion queue that
/// retention and the pending-object sweeper work off.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "A queue of the database, not a collection type.")]
public interface IStorageObjectDeletionQueue
{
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
