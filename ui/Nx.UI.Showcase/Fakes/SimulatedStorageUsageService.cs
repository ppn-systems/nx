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
    public Task<StorageUsageSnapshot> MeasureAsync(int otherAccountCount, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.BuildSnapshot(Math.Max(0, otherAccountCount)));
    }

    /// <inheritdoc />
    public Task<StorageUsageSnapshot> ClearCacheAsync(int otherAccountCount, CancellationToken ct = default)
    {
        _ = ct;
        _cacheCleared = true;
        return Task.FromResult(this.BuildSnapshot(Math.Max(0, otherAccountCount)));
    }

    private StorageUsageSnapshot BuildSnapshot(int otherAccounts)
    {
        const long mediaBytes = 742_400_000L;
        long cacheBytes = _cacheCleared ? 0L : 148_900_000L;
        const long systemBytes = 52_428_800L;
        long otherAccountBytes = otherAccounts * 124_000_000L;
        long appTotal = mediaBytes + cacheBytes + systemBytes + otherAccountBytes;

        const long capacity = 256L * 1024L * 1024L * 1024L;
        const long free = 68L * 1024L * 1024L * 1024L;
        long otherApps = Math.Max(0L, capacity - free - appTotal);

        return new StorageUsageSnapshot
        {
            DriveLabel = "Local Disk (C:)",
            AppTotalBytes = appTotal,
            MediaBytes = mediaBytes,
            CacheBytes = cacheBytes,
            SystemDataBytes = systemBytes,
            OtherAccountsBytes = otherAccountBytes,
            DriveCapacityBytes = capacity,
            DriveOtherAppsBytes = otherApps,
            DriveFreeBytes = free,
            MeasuredAtUtc = _time.GetUtcNow(),
        };
    }
}
