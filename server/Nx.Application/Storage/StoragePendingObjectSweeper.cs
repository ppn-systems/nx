// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Storage;
using Nx.Application.Internal;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// Periodically removes abandoned pending uploads: for each organization it deletes the stored object through the
/// inspector first and only then the pending row, so a transient object-store failure is retried on the next pass.
/// </summary>
public sealed class StoragePendingObjectSweeper
{
    private readonly IStorageObjectStore _store;
    private readonly IStoredObjectInspector _inspector;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _retention;
    private readonly int _batchSize;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="StoragePendingObjectSweeper"/>.</summary>
    public StoragePendingObjectSweeper(
        IStorageObjectStore store,
        IStoredObjectInspector inspector,
        TimeProvider time,
        TimeSpan interval,
        TimeSpan retention,
        int batchSize,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(inspector);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retention, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        _store = store;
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
        IReadOnlyList<OrganizationId> organizations = await _store.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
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

    private async Task SweepOrganizationAsync(OrganizationId organizationId, DateTimeOffset cutoff, CancellationToken ct)
    {
        IReadOnlyList<PendingObjectRef> expired = await _store
            .ListExpiredPendingObjectsAsync(organizationId, cutoff, _batchSize, ct)
            .ConfigureAwait(false);

        int removed = 0;
        int deferred = 0;
        for (int i = 0; i < expired.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PendingObjectRef item = expired[i];
            bool objectGone = await _inspector
                .DeleteAsync(organizationId, item.Id, item.ObjectKey, ct)
                .ConfigureAwait(false);
            if (!objectGone)
            {
                deferred++;
                continue;
            }

            if (await _store.DeletePendingObjectAsync(organizationId, item.Id, ct).ConfigureAwait(false))
            {
                removed++;
            }
        }

        if (removed > 0)
        {
            _logger.StoragePendingSwept(organizationId.Value, removed);
        }

        if (deferred > 0)
        {
            _logger.StoragePendingSweepDeferred(organizationId.Value, deferred);
        }
    }
}
