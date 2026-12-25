// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage;

/// <summary>
/// Local disk <see cref="IStorageUsageService"/> measuring the app's local data directory and host drive.
/// </summary>
public sealed class LocalStorageUsageService : IStorageUsageService
{
    private readonly string _rootDir;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="LocalStorageUsageService"/>.</summary>
    public LocalStorageUsageService(TimeProvider? time = null, string? rootDirectory = null)
    {
        _time = time ?? TimeProvider.System;
        _rootDir = string.IsNullOrWhiteSpace(rootDirectory)
            ? ClientStoragePaths.AppDataRootDirectory
            : rootDirectory;
    }

    /// <inheritdoc />
    public Task<StorageUsageSnapshot> MeasureAsync(CancellationToken ct = default)
        => Task.Run(() => this.MeasureCore(ct), ct);

    /// <inheritdoc />
    public Task<StorageUsageSnapshot> ClearCacheAsync(CancellationToken ct = default)
        => Task.Run(() =>
        {
            MediaDiskCache.ClearAll(Path.Combine(_rootDir, "media"), _time, ct);
            return this.MeasureCore(ct);
        }, ct);

    private StorageUsageSnapshot MeasureCore(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        long mediaBytes = SumDirectoryBytes(Path.Combine(_rootDir, "media"));
        long appTotal = SumDirectoryBytes(_rootDir);
        (string driveLabel, long capacity, long free) = ReadDriveMetrics(_rootDir);

        return new StorageUsageSnapshot
        {
            DriveLabel = driveLabel,
            AppTotalBytes = appTotal,
            MediaBytes = mediaBytes,
            SystemDataBytes = Math.Max(0L, appTotal - mediaBytes),
            DriveCapacityBytes = capacity,
            DriveOtherAppsBytes = Math.Max(0L, capacity - free - appTotal),
            DriveFreeBytes = free,
            MeasuredAtUtc = _time.GetUtcNow(),
        };
    }

    private static long SumDirectoryBytes(string path)
    {
        if (!Directory.Exists(path))
        {
            return 0L;
        }

        long total = 0L;
        try
        {
            foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Ignore inaccessible files.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return total;
        }

        return total;
    }

    private static (string Label, long Capacity, long Free) ReadDriveMetrics(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(root))
            {
                DriveInfo drive = new(root);
                if (drive.IsReady)
                {
                    string cleanName = drive.Name.TrimEnd('\\', '/');
                    string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? cleanName
                        : $"{drive.VolumeLabel} ({cleanName})";
                    return (label, Math.Max(1L, drive.TotalSize), Math.Max(0L, drive.AvailableFreeSpace));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Fall back to default metrics if drive info is unavailable.
        }

        // Unknown: the screen shows nothing about the drive.
        return (string.Empty, 0L, 0L);
    }
}
