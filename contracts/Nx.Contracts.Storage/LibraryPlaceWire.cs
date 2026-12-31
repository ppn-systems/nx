// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>Files of one channel or customer conversation, or of all 1-1 rooms together.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LibraryPlaceWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static LibraryPlaceWire Create() => new();

    /// <summary>Room or conversation.</summary>
    [SerializeOrder(0)]
    public Guid PlaceId { get; set; }

    /// <summary>Kind of place.</summary>
    [SerializeOrder(1)]
    public LibraryPlace Place { get; set; }

    /// <summary>Name of the channel or conversation; empty for the 1-1 rooms together and where the reader is not told.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The channel is private.</summary>
    [SerializeOrder(3)]
    public bool IsPrivate { get; set; }

    /// <summary>The channel is archived.</summary>
    [SerializeOrder(4)]
    public bool IsArchived { get; set; }

    /// <summary>The channel is deleted.</summary>
    [SerializeOrder(5)]
    public bool IsDeleted { get; set; }

    /// <summary>Files.</summary>
    [SerializeOrder(6)]
    public long Count { get; set; }

    /// <summary>Their stored bytes.</summary>
    [SerializeOrder(7)]
    public long SizeBytes { get; set; }
}
