// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage;

/// <summary>What happened to one file of a deletion.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LibraryDeletionWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static LibraryDeletionWire Create() => new();

    /// <summary>Stored object asked for.</summary>
    [SerializeOrder(0)]
    public Guid ObjectId { get; set; }

    /// <summary>
    /// Ok when deleted; not found; forbidden when not allowed; conflict when under legal hold; unavailable when the server
    /// did not reach it, and it may be asked again.
    /// </summary>
    [SerializeOrder(1)]
    public OpStatus Status { get; set; }
}
