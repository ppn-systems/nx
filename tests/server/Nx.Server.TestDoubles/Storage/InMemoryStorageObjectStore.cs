// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Server.TestDoubles.Storage;

/// <summary>
/// Thread-safe, organization-isolated in-memory implementation of <see cref="IStorageObjectStore"/> for tests.
/// </summary>
public sealed class InMemoryStorageObjectStore : IStorageObjectStore, IStorageObjectDeletionQueue, IOrganizationDirectory
{
    private readonly Lock _gate = new();
    private int _claimStatements;
    private int _completeStatements;
    private int _failureStatements;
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

    /// <summary>Test hook for <see cref="AttachmentSendFacts.ReferencedByMessage"/> (the store holds no messages); unset means never referenced.</summary>
    public Func<OrganizationId, StorageObjectId, bool>? ReferenceProbe { get; set; }

    /// <summary>Test hook for <see cref="AttachmentSendFacts.AlreadySent"/>; unset means never sent.</summary>
    public Func<OrganizationId, MemberId, Guid, bool>? ClientMessageProbe { get; set; }

    /// <inheritdoc />
    public async Task<AttachmentSendFacts?> GetAttachmentSendFactsAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId senderId,
        Guid clientMessageId,
        CancellationToken ct = default)
    {
        StorageObjectRecord? record = await this.GetObjectAsync(organizationId, objectId, ct).ConfigureAwait(false);
        return record is null
            ? null
            : new AttachmentSendFacts(
                record,
                this.ClientMessageProbe?.Invoke(organizationId, senderId, clientMessageId) ?? false,
                this.ReferenceProbe?.Invoke(organizationId, objectId) ?? false);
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
                    && kv.Value.CreatedAt < createdBeforeUtc
                    && kv.Value.Purpose != StorageObjectPurpose.StaffRecordFile)
                .OrderBy(static kv => kv.Value.CreatedAt)
                .Take(limit)
                .Select(static kv => new PendingObjectRef(kv.Value.Id, kv.Value.ObjectKey))];
            return Task.FromResult(items);
        }
    }

    /// <summary>Statements a real store would run to claim expired pending rows (asserted by the round-trip tests).</summary>
    public int ClaimStatementCount => Volatile.Read(ref _claimStatements);

    /// <summary>Statements a real store would run to complete confirmed deletions (asserted by the round-trip tests).</summary>
    public int CompleteStatementCount => Volatile.Read(ref _completeStatements);

    /// <summary>Statements a real store would run to record failed deletions (asserted by the round-trip tests).</summary>
    public int FailureStatementCount => Volatile.Read(ref _failureStatements);

    /// <inheritdoc />
    public Task<IReadOnlyList<StorageObjectId>> DeleteExpiredPendingObjectsAsync(
        OrganizationId organizationId,
        IReadOnlyList<StorageObjectId> objectIds,
        DateTimeOffset createdBeforeUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        _ = ct;
        List<StorageObjectId> removed = [];
        if (objectIds.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<StorageObjectId>>(removed);
        }

        _ = Interlocked.Increment(ref _claimStatements);
        lock (_gate)
        {
            foreach (StorageObjectId id in objectIds)
            {
                if (_objects.TryGetValue((organizationId, id), out StorageObjectRecord? record)
                    && record.Status == StorageObjectStatus.Pending
                    && record.CreatedAt < createdBeforeUtc
                    && record.Purpose != StorageObjectPurpose.StaffRecordFile
                    && _objects.Remove((organizationId, id)))
                {
                    removed.Add(id);
                }
            }
        }

        return Task.FromResult<IReadOnlyList<StorageObjectId>>(removed);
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

    private readonly HashSet<(OrganizationId OrganizationId, RoomId RoomId)> _heldRooms = [];

    /// <summary>Test helper: puts a room under legal hold, as far as the queue of deletions looks.</summary>
    public void HoldRoom(OrganizationId organizationId, RoomId roomId)
    {
        lock (_gate)
        {
            _ = _heldRooms.Add((organizationId, roomId));
        }
    }

    private bool IsHeld(StorageObjectRecord record)
        => record.RoomId is { } room && _heldRooms.Contains((record.OrganizationId, room));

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
                    && state.NextAttemptAt <= nowUtc
                    && !this.IsHeld(kv.Value))
                .Take(limit)
                .Select(kv => new PendingObjectDeletion(kv.Value.Id, kv.Value.ObjectKey, _deletionQueue[kv.Key].Attempts,
                    _objects.Values.Any(o => o.OrganizationId == organizationId
                        && o.ObjectKey == kv.Value.ObjectKey
                        && o.Id != kv.Value.Id
                        && (o.Status != StorageObjectStatus.PendingDelete || this.IsHeld(o)))))];
            return Task.FromResult(items);
        }
    }

    /// <inheritdoc />
    public Task QueueAbandonedStaffUploadsAsync(OrganizationId organizationId, DateTimeOffset createdBeforeUtc, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            foreach (((OrganizationId OrganizationId, StorageObjectId ObjectId) key, StorageObjectRecord record) in _objects
                .Where(kv => kv.Key.OrganizationId == organizationId
                    && kv.Value.Status == StorageObjectStatus.Pending
                    && kv.Value.Purpose == StorageObjectPurpose.StaffRecordFile
                    && kv.Value.CreatedAt < createdBeforeUtc)
                .Take(limit)
                .ToArray())
            {
                _objects[key] = record with { Status = StorageObjectStatus.PendingDelete };
                _deletionQueue[key] = (0, nowUtc);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PendingObjectRef>> ListAbandonedStaffDeletionsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IReadOnlyList<PendingObjectRef> items = [.. _objects
                .Where(kv => kv.Key.OrganizationId == organizationId
                    && kv.Value.Status == StorageObjectStatus.PendingDelete
                    && kv.Value.Purpose == StorageObjectPurpose.StaffRecordFile
                    && kv.Value.CommittedAt is null)
                .Take(limit)
                .Select(static kv => new PendingObjectRef(kv.Value.Id, kv.Value.ObjectKey))];
            return Task.FromResult(items);
        }
    }

    /// <inheritdoc />
    public Task<int> CompleteObjectDeletionsAsync(OrganizationId organizationId, IReadOnlyList<StorageObjectId> objectIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        _ = ct;
        if (objectIds.Count == 0)
        {
            return Task.FromResult(0);
        }

        _ = Interlocked.Increment(ref _completeStatements);
        int removed = 0;
        lock (_gate)
        {
            foreach (StorageObjectId id in objectIds)
            {
                if (_objects.TryGetValue((organizationId, id), out StorageObjectRecord? record)
                    && record.Status == StorageObjectStatus.PendingDelete)
                {
                    _ = _deletionQueue.Remove((organizationId, id));
                    if (_objects.Remove((organizationId, id)))
                    {
                        removed++;
                    }
                }
            }
        }

        return Task.FromResult(removed);
    }

    /// <inheritdoc />
    public Task RecordObjectDeletionFailuresAsync(OrganizationId organizationId, IReadOnlyList<ObjectDeletionRetry> retries, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(retries);
        _ = ct;
        if (retries.Count == 0)
        {
            return Task.CompletedTask;
        }

        _ = Interlocked.Increment(ref _failureStatements);
        lock (_gate)
        {
            foreach (ObjectDeletionRetry retry in retries)
            {
                if (_deletionQueue.TryGetValue((organizationId, retry.Id), out (int Attempts, DateTimeOffset NextAttemptAt) state))
                {
                    _deletionQueue[(organizationId, retry.Id)] = (state.Attempts + 1, retry.NextAttemptUtc);
                }
            }
        }

        return Task.CompletedTask;
    }
}
