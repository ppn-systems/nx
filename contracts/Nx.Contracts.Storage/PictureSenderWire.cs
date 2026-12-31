// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>Pictures of one sender.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PictureSenderWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static PictureSenderWire Create() => new();

    /// <summary>Sender.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Display name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The sender was erased.</summary>
    [SerializeOrder(2)]
    public bool IsErased { get; set; }

    /// <summary>Pictures.</summary>
    [SerializeOrder(3)]
    public long Count { get; set; }

    /// <summary>Stored bytes.</summary>
    [SerializeOrder(4)]
    public long SizeBytes { get; set; }
}
