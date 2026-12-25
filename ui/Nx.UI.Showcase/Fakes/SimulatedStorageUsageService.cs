// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Showcase.Fakes;

/// <summary>
/// Deterministic <see cref="IStorageUsageService"/> for unit tests and headless showcase sessions.
/// </summary>
public sealed class SimulatedStorageUsageService(TimeProvider? time = null) : IStorageUsageService
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private bool _cacheCleared;

    /// <inheritdoc />
    public Task<StorageUsageSnapshot> MeasureAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.BuildSnapshot());
    }

    /// <inheritdoc />
    public Task<StorageUsageSnapshot> ClearCacheAsync(CancellationToken ct = default)
    {
        _ = ct;
        _cacheCleared = true;
        return Task.FromResult(this.BuildSnapshot());
    }

    private StorageUsageSnapshot BuildSnapshot()
    {
        long mediaBytes = _cacheCleared ? 0L : 742_400_000L;
        const long systemBytes = 52_428_800L;
        long appTotal = mediaBytes + systemBytes;

        const long capacity = 256L * 1024L * 1024L * 1024L;
        const long free = 68L * 1024L * 1024L * 1024L;

        return new StorageUsageSnapshot
        {
            DriveLabel = "Local Disk (C:)",
            AppTotalBytes = appTotal,
            MediaBytes = mediaBytes,
            SystemDataBytes = systemBytes,
            DriveCapacityBytes = capacity,
            DriveOtherAppsBytes = Math.Max(0L, capacity - free - appTotal),
            DriveFreeBytes = free,
            MeasuredAtUtc = _time.GetUtcNow(),
        };
    }
}
