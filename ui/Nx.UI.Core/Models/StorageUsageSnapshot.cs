// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Models;

/// <summary>
/// Snapshot of local storage consumption for the Storage Management settings view.
/// </summary>
public sealed record StorageUsageSnapshot
{
    /// <summary>Display label of the drive hosting local app data (e.g. <c>Local Disk (C:)</c>).</summary>
    public required string DriveLabel { get; init; }

    /// <summary>Total bytes used by the app across media, cache, system data, and other accounts.</summary>
    public required long AppTotalBytes { get; init; }

    /// <summary>Bytes used by downloaded photos, videos, and files.</summary>
    public required long MediaBytes { get; init; }

    /// <summary>Bytes used by temporary cache that can be safely cleared.</summary>
    public required long CacheBytes { get; init; }

    /// <summary>Bytes used by core messages and settings.</summary>
    public required long SystemDataBytes { get; init; }

    /// <summary>Bytes used by other signed-in accounts on this device.</summary>
    public required long OtherAccountsBytes { get; init; }

    /// <summary>Total capacity of the host drive in bytes.</summary>
    public required long DriveCapacityBytes { get; init; }

    /// <summary>Bytes used on the host drive by other applications.</summary>
    public required long DriveOtherAppsBytes { get; init; }

    /// <summary>Available free space on the host drive in bytes.</summary>
    public required long DriveFreeBytes { get; init; }

    /// <summary>Timestamp when this measurement was taken.</summary>
    public required DateTimeOffset MeasuredAtUtc { get; init; }
}
