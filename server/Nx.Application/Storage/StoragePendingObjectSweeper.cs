// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Internal;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// Periodically removes abandoned pending uploads: for each organization it removes the
/// pending row first (guarded by status and age) and only then the stored object, so a committed row never loses its object.
/// </summary>
public sealed class StoragePendingObjectSweeper
{
    private readonly IStorageObjectDeletionQueue _store;
    private readonly IOrganizationDirectory _organizations;
    private readonly IStoredObjectClient _inspector;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _retention;
    private readonly int _batchSize;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="StoragePendingObjectSweeper"/>.</summary>
    public StoragePendingObjectSweeper(
        IStorageObjectDeletionQueue store,
        IOrganizationDirectory organizations,
        IStoredObjectClient inspector,
        TimeProvider time,
        TimeSpan interval,
        TimeSpan retention,
        int batchSize,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(organizations);
        ArgumentNullException.ThrowIfNull(inspector);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retention, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        _store = store;
        _organizations = organizations;
        _inspector = inspector;
        _time = time;
        _interval = interval;
        _retention = retention;
        _batchSize = batchSize;
        _logger = logger;
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failing sweep must not stop the periodic loop.")]
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(_interval, _time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await this.SweepAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    _logger.StoragePendingSweepFailed(ex, "pass");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>Runs one sweep pass over every organization.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "One organization failing must not block the others.")]
    public async Task SweepAsync(CancellationToken ct)
    {
        IReadOnlyList<OrganizationId> organizations = await _organizations.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
        DateTimeOffset cutoff = _time.GetUtcNow() - _retention;
        for (int i = 0; i < organizations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await this.SweepOrganizationAsync(organizations[i], cutoff, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.StoragePendingSweepFailed(ex, "organization");
            }
        }
    }

    // A staff scan that was uploaded and never filed: its row stays until the store confirms, so a failed deletion is
    // tried again here. The purge is not asked, which a legal hold or an operator may have stopped.
    private async Task SweepStaffUploadsAsync(OrganizationId organizationId, DateTimeOffset cutoff, CancellationToken ct)
    {
        DateTimeOffset now = _time.GetUtcNow();
        await _store.QueueAbandonedStaffUploadsAsync(organizationId, cutoff, now, _batchSize, ct).ConfigureAwait(false);
        IReadOnlyList<PendingObjectRef> queued = await _store
            .ListAbandonedStaffDeletionsAsync(organizationId, _batchSize, ct)
            .ConfigureAwait(false);

        List<StorageObjectId> gone = [];
        List<ObjectDeletionRetry> failed = [];
        foreach (PendingObjectRef item in queued)
        {
            if (await _inspector.DeleteAsync(organizationId, item.Id, item.ObjectKey, ct).ConfigureAwait(false))
            {
                gone.Add(item.Id);
            }
            else
            {
                failed.Add(new ObjectDeletionRetry(item.Id, now));
            }
        }

        if (gone.Count > 0)
        {
            _ = await _store.CompleteObjectDeletionsAsync(organizationId, gone, ct).ConfigureAwait(false);
            _logger.StoragePendingSwept(organizationId.Value, gone.Count);
        }

        if (failed.Count > 0)
        {
            // Moves them behind the others, so that one object the store keeps refusing does not fill every batch.
            await _store.RecordObjectDeletionFailuresAsync(organizationId, failed, ct).ConfigureAwait(false);
            _logger.StoragePendingSweepDeferred(organizationId.Value, failed.Count);
        }
    }

    private async Task SweepOrganizationAsync(OrganizationId organizationId, DateTimeOffset cutoff, CancellationToken ct)
    {
        try
        {
            await this.SweepStaffUploadsAsync(organizationId, cutoff, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // The general pass below does not depend on this one. The type only: a message can quote a row.
            _logger.StoragePendingStaffSweepFailed(organizationId.Value, ex.GetType().Name);
        }

        IReadOnlyList<PendingObjectRef> expired = await _store
            .ListExpiredPendingObjectsAsync(organizationId, cutoff, _batchSize, ct)
            .ConfigureAwait(false);

        if (expired.Count == 0)
        {
            return;
        }

        Dictionary<Guid, string> keys = new(expired.Count);
        List<StorageObjectId> ids = new(expired.Count);
        for (int i = 0; i < expired.Count; i++)
        {
            keys[expired[i].Id.Value] = expired[i].ObjectKey;
            ids.Add(expired[i].Id);
        }

        // Claim every listed row with one guarded statement (still pending and older than the cutoff). A concurrent commit wins or loses
        // atomically: when it wins the row is not returned and the object is kept; the object is deleted only for rows this pass removed,
        // so a committed row can never point at a deleted object.
        IReadOnlyList<StorageObjectId> claimed = await _store
            .DeleteExpiredPendingObjectsAsync(organizationId, ids, cutoff, ct)
            .ConfigureAwait(false);

        int removed = 0;
        int orphaned = 0;
        for (int i = 0; i < claimed.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            StorageObjectId id = claimed[i];
            if (!keys.TryGetValue(id.Value, out string? key))
            {
                continue;
            }

            removed++;
            if (!await _inspector.DeleteAsync(organizationId, id, key, ct).ConfigureAwait(false))
            {
                // The row is already gone; an orphaned object is harmless (a bucket lifecycle rule reclaims it) and is never logged by key.
                orphaned++;
            }
        }

        if (removed > 0)
        {
            _logger.StoragePendingSwept(organizationId.Value, removed);
        }

        if (orphaned > 0)
        {
            _logger.StoragePendingSweepDeferred(organizationId.Value, orphaned);
        }
    }
}
