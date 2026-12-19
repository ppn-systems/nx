// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Storage;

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
}
