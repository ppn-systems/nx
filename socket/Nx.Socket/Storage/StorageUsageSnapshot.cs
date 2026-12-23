// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;

namespace Nx.Socket.Storage;

/// <summary>Stored bytes of one purpose.</summary>
public sealed record StoragePurposeSnapshot(StorageObjectPurpose Purpose, long SizeBytes);

/// <summary>Stored bytes uploaded in one month (UTC).</summary>
public sealed record StorageMonthSnapshot(long MonthStartUnixMs, long SizeBytes);

/// <summary>Stored bytes of one member or room.</summary>
public sealed record StorageHolderSnapshot(Guid Id, string Name, long SizeBytes);

/// <summary>The storage use and limit of the organization; the figures are zero and empty unless <see cref="Status"/> is Ok.</summary>
public sealed record StorageUsageSnapshot
{
    /// <summary>Outcome of the request.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Every stored byte.</summary>
    public long TotalBytes { get; init; }

    /// <summary>Part of the total in uploads not yet completed.</summary>
    public long PendingBytes { get; init; }

    /// <summary>Part of the total waiting for deletion.</summary>
    public long WaitingBytes { get; init; }

    /// <summary>Bytes of direct messages.</summary>
    public long DirectMessageBytes { get; init; }

    /// <summary>Bytes of rooms not listed by name.</summary>
    public long OtherRoomBytes { get; init; }

    /// <summary>The organization's limit, or 0.</summary>
    public long LimitBytes { get; init; }

    /// <summary>The operator's ceiling, or 0.</summary>
    public long CeilingBytes { get; init; }

    /// <summary>Use by purpose.</summary>
    public IReadOnlyList<StoragePurposeSnapshot> Purposes { get; init; } = [];

    /// <summary>Use by month of upload, oldest first.</summary>
    public IReadOnlyList<StorageMonthSnapshot> Months { get; init; } = [];

    /// <summary>Members with the most, largest first.</summary>
    public IReadOnlyList<StorageHolderSnapshot> Members { get; init; } = [];

    /// <summary>Rooms with the most, largest first.</summary>
    public IReadOnlyList<StorageHolderSnapshot> Rooms { get; init; } = [];

    /// <summary>When the server read the figures.</summary>
    public long AsOfUnixMs { get; init; }
}

/// <summary>Use against the limit that applies; both are 0 without a limit.</summary>
public sealed record StorageLevelSnapshot(OpStatus Status, long LimitBytes, long UsedBytes);
