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

    /// <summary>Total bytes of the app's files on this device.</summary>
    public required long AppTotalBytes { get; init; }

    /// <summary>Bytes of the downloaded photos, videos, and files of every account; they can be cleared.</summary>
    public required long MediaBytes { get; init; }

    /// <summary>Bytes of everything else the app keeps: messages, settings, captures.</summary>
    public required long SystemDataBytes { get; init; }

    /// <summary>Total capacity of the host drive in bytes; 0 when the drive cannot be read.</summary>
    public required long DriveCapacityBytes { get; init; }

    /// <summary>Bytes used on the host drive by other applications.</summary>
    public required long DriveOtherAppsBytes { get; init; }

    /// <summary>Available free space on the host drive in bytes.</summary>
    public required long DriveFreeBytes { get; init; }

    /// <summary>Timestamp when this measurement was taken.</summary>
    public required DateTimeOffset MeasuredAtUtc { get; init; }
}
