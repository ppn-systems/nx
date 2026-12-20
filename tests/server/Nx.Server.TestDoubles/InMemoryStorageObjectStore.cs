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
    private readonly Dictionary<(OrganizationId OrganizationId, StorageObjectId ObjectId), StorageObjectRecord> _objects = [];
    private readonly Dictionary<(OrganizationId OrganizationId, StorageObjectId ObjectId), (int Attempts, DateTimeOffset NextAttemptAt)> _deletionQueue = [];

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
    public Task<bool> CloneCommittedObjectAsync(
        OrganizationId organizationId,
        StorageObjectId sourceObjectId,
        StorageObjectId cloneObjectId,
        RoomId destinationRoomId,
        MemberId uploaderId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_objects.TryGetValue((organizationId, sourceObjectId), out StorageObjectRecord? source)
                || source.Purpose != Nx.Contracts.Storage.StorageObjectPurpose.ChatAttachment
                || source.Status != StorageObjectStatus.Committed
                || _objects.ContainsKey((organizationId, cloneObjectId)))
            {
                return Task.FromResult(false);
            }

            _objects[(organizationId, cloneObjectId)] = source with
            {
                Id = cloneObjectId,
                UploaderId = uploaderId,
                RoomId = destinationRoomId,
                Status = StorageObjectStatus.Committed,
                CreatedAt = nowUtc,
                CommittedAt = nowUtc,
            };
            return Task.FromResult(true);
        }
    }

    /// <summary>Test hook answering <see cref="IsObjectReferencedByMessageAsync"/> (the store holds no messages); unset means never referenced.</summary>
    public Func<OrganizationId, StorageObjectId, bool>? ReferenceProbe { get; set; }

    /// <summary>Test hook answering <see cref="IsClientMessageAlreadySentAsync"/>; unset means never sent.</summary>
    public Func<OrganizationId, MemberId, Guid, bool>? ClientMessageProbe { get; set; }

    /// <inheritdoc />
    public Task<bool> IsClientMessageAlreadySentAsync(OrganizationId organizationId, MemberId senderId, Guid clientMessageId, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.ClientMessageProbe?.Invoke(organizationId, senderId, clientMessageId) ?? false);
    }

    /// <inheritdoc />
    public Task<bool> IsObjectReferencedByMessageAsync(OrganizationId organizationId, StorageObjectId objectId, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.ReferenceProbe?.Invoke(organizationId, objectId) ?? false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<OrganizationId> ids = [.. _objects.Keys.Select(static k => k.OrganizationId).Distinct()];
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
                .Where(kv => kv.Key.OrganizationId == organizationId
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

    /// <summary>Test helper: number of object rows of <paramref name="organizationId"/>.</summary>
    public int CountObjects(OrganizationId organizationId)
    {
        lock (_gate)
        {
            return _objects.Keys.Count(k => k.OrganizationId == organizationId);
        }
    }

    /// <summary>Test helper: queues a committed object for deletion the way the retention purge does.</summary>
    public void QueueForDeletion(OrganizationId organizationId, StorageObjectId objectId, DateTimeOffset nextAttemptAt)
    {
        lock (_gate)
        {
            if (_objects.TryGetValue((organizationId, objectId), out StorageObjectRecord? record))
            {
                _objects[(organizationId, objectId)] = record with { Status = StorageObjectStatus.PendingDelete };
                _deletionQueue[(organizationId, objectId)] = (0, nextAttemptAt);
            }
        }
    }

    /// <summary>Test helper: failed attempts and next due time of a queued object, or <see langword="null"/> when it is not queued.</summary>
    public (int Attempts, DateTimeOffset NextAttemptAt)? GetDeletionState(OrganizationId organizationId, StorageObjectId objectId)
    {
        lock (_gate)
        {
            return _deletionQueue.TryGetValue((organizationId, objectId), out (int Attempts, DateTimeOffset NextAttemptAt) state) ? state : null;
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PendingObjectDeletion>> ListObjectsPendingDeletionAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<PendingObjectDeletion> items = [.. _objects
                .Where(kv => kv.Key.OrganizationId == organizationId
                    && kv.Value.Status == StorageObjectStatus.PendingDelete
                    && _deletionQueue.TryGetValue(kv.Key, out (int Attempts, DateTimeOffset NextAttemptAt) state)
                    && state.NextAttemptAt <= nowUtc)
                .Take(limit)
                .Select(kv => new PendingObjectDeletion(kv.Value.Id, kv.Value.ObjectKey, _deletionQueue[kv.Key].Attempts,
                    _objects.Values.Any(o => o.OrganizationId == organizationId
                        && o.ObjectKey == kv.Value.ObjectKey
                        && o.Id != kv.Value.Id
                        && o.Status != StorageObjectStatus.PendingDelete)))];
            return Task.FromResult(items);
        }
    }

    /// <inheritdoc />
    public Task<bool> CompleteObjectDeletionAsync(OrganizationId organizationId, StorageObjectId objectId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_objects.TryGetValue((organizationId, objectId), out StorageObjectRecord? record)
                && record.Status == StorageObjectStatus.PendingDelete)
            {
                _ = _deletionQueue.Remove((organizationId, objectId));
                return Task.FromResult(_objects.Remove((organizationId, objectId)));
            }

            return Task.FromResult(false);
        }
    }

    /// <inheritdoc />
    public Task RecordObjectDeletionFailureAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        DateTimeOffset nextAttemptUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_deletionQueue.TryGetValue((organizationId, objectId), out (int Attempts, DateTimeOffset NextAttemptAt) state))
            {
                _deletionQueue[(organizationId, objectId)] = (state.Attempts + 1, nextAttemptUtc);
            }

            return Task.CompletedTask;
        }
    }
}
