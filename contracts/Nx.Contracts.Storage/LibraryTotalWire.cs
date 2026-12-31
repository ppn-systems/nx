// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>Files of one kind of place and one kind of file.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LibraryTotalWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static LibraryTotalWire Create() => new();

    /// <summary>Kind of place.</summary>
    [SerializeOrder(0)]
    public LibraryPlace Place { get; set; }

    /// <summary>Kind of file.</summary>
    [SerializeOrder(1)]
    public LibraryFileKind Kind { get; set; }

    /// <summary>Files.</summary>
    [SerializeOrder(2)]
    public long Count { get; set; }

    /// <summary>Their stored bytes.</summary>
    [SerializeOrder(3)]
    public long SizeBytes { get; set; }
}
