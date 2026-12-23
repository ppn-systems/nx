// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>
/// Stored bytes uploaded in one calendar month (UTC) that are not waiting for deletion.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StorageMonthUsageWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static StorageMonthUsageWire Create() => new();

    /// <summary>Start of the month in UTC Unix milliseconds.</summary>
    [SerializeOrder(0)]
    public long MonthStartUnixMs { get; set; }

    /// <summary>Stored bytes.</summary>
    [SerializeOrder(1)]
    public long SizeBytes { get; set; }
}
