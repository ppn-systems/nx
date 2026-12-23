// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>
/// Stored bytes of one purpose, not counting files waiting for deletion.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StoragePurposeUsageWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static StoragePurposeUsageWire Create() => new();

    /// <summary>Purpose of the files.</summary>
    [SerializeOrder(0)]
    public StorageObjectPurpose Purpose { get; set; }

    /// <summary>Stored bytes.</summary>
    [SerializeOrder(1)]
    public long SizeBytes { get; set; }
}
