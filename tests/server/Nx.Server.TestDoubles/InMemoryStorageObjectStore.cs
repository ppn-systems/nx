// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Server.TestDoubles;

/// <summary>
/// Thread-safe, organization-isolated in-memory implementation of <see cref="IStorageObjectStore"/> for tests.
/// </summary>
public sealed class InMemoryStorageObjectStore : IStorageObjectStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(OrganizationId OrgId, StorageObjectId ObjectId), StorageObjectRecord> _objects = [];

    /// <inheritdoc />
    public Task CreatePendingObjectAsync(
        OrganizationId organizationId,
        StorageObjectRecord record,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        _ = ct;
        lock (_gate)
        {
            _objects[(organizationId, record.Id)] = record;
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    public Task<StorageObjectRecord?> GetObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            return Task.FromResult(_objects.GetValueOrDefault((organizationId, objectId)));
        }
    }

    /// <inheritdoc />
    public Task<bool> CommitObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId uploaderId,
        DateTimeOffset committedAtUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_objects.TryGetValue((organizationId, objectId), out StorageObjectRecord? record)
                || record.UploaderId != uploaderId
                || record.Status != StorageObjectStatus.Pending)
            {
                return Task.FromResult(false);
            }

            _objects[(organizationId, objectId)] = record with
            {
                Status = StorageObjectStatus.Committed,
                CommittedAt = committedAtUtc,
            };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<OrganizationId> ids = [.. _objects.Keys.Select(static k => k.OrgId).Distinct()];
            return Task.FromResult(ids);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PendingObjectRef>> ListExpiredPendingObjectsAsync(
        OrganizationId organizationId,
        DateTimeOffset createdBeforeUtc,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<PendingObjectRef> items = [.. _objects
                .Where(kv => kv.Key.OrgId == organizationId
                    && kv.Value.Status == StorageObjectStatus.Pending
                    && kv.Value.CreatedAt < createdBeforeUtc)
                .OrderBy(static kv => kv.Value.CreatedAt)
                .Take(limit)
                .Select(static kv => new PendingObjectRef(kv.Value.Id, kv.Value.ObjectKey))];
            return Task.FromResult(items);
        }
    }

    /// <inheritdoc />
    public Task<bool> DeleteExpiredPendingObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        DateTimeOffset createdBeforeUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_objects.TryGetValue((organizationId, objectId), out StorageObjectRecord? record)
                && record.Status == StorageObjectStatus.Pending
                && record.CreatedAt < createdBeforeUtc)
            {
                return Task.FromResult(_objects.Remove((organizationId, objectId)));
            }

            return Task.FromResult(false);
        }
    }
}
