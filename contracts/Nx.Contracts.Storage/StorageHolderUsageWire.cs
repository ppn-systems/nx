// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>
/// Stored bytes of one member or one room.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StorageHolderUsageWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static StorageHolderUsageWire Create() => new();

    /// <summary>Member display name, or room name.</summary>
    [SerializeOrder(0)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Stored bytes.</summary>
    [SerializeOrder(1)]
    public long SizeBytes { get; set; }
}
