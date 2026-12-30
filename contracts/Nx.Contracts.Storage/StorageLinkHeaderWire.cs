// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>
/// One header the signature of a storage link covers, to be sent with the request as it is.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StorageLinkHeaderWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static StorageLinkHeaderWire Create() => new();

    /// <summary>Header name.</summary>
    [SerializeOrder(0)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Header value.</summary>
    [SerializeOrder(1)]
    public string Value { get; set; } = string.Empty;
}
