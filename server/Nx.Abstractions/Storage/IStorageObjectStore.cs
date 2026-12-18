// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
}
