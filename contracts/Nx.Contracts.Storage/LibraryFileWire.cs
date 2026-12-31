// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>One file of the library. It carries no text of a message and no link.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LibraryFileWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static LibraryFileWire Create() => new();

    /// <summary>Stored object.</summary>
    [SerializeOrder(0)]
    public Guid ObjectId { get; set; }

    /// <summary>Message that holds it; empty when none does.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>Kind of place.</summary>
    [SerializeOrder(2)]
    public LibraryPlace Place { get; set; }

    /// <summary>Kind of file.</summary>
    [SerializeOrder(3)]
    public LibraryFileKind Kind { get; set; }

    /// <summary>Room or customer conversation; empty when there is none.</summary>
    [SerializeOrder(4)]
    public Guid PlaceId { get; set; }

    /// <summary>Name of the room or customer conversation, or for a 1-1 conversation of the other person.</summary>
    [SerializeOrder(5)]
    public string PlaceName { get; set; } = string.Empty;

    /// <summary>The channel is archived.</summary>
    [SerializeOrder(6)]
    public bool PlaceIsArchived { get; set; }

    /// <summary>The channel is deleted.</summary>
    [SerializeOrder(7)]
    public bool PlaceIsDeleted { get; set; }

    /// <summary>Member who sent it; empty for a customer and for files that name nobody.</summary>
    [SerializeOrder(8)]
    public Guid SenderId { get; set; }

    /// <summary>Name of the sender.</summary>
    [SerializeOrder(9)]
    public string SenderName { get; set; } = string.Empty;

    /// <summary>The sender was erased.</summary>
    [SerializeOrder(10)]
    public bool SenderIsErased { get; set; }

    /// <summary>A customer sent it.</summary>
    [SerializeOrder(11)]
    public bool SenderIsCustomer { get; set; }

    /// <summary>When the file was stored.</summary>
    [SerializeOrder(12)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Size of the file.</summary>
    [SerializeOrder(13)]
    public long SizeBytes { get; set; }

    /// <summary>Width in pixels as the sending app declared it, or 0.</summary>
    [SerializeOrder(14)]
    public int Width { get; set; }

    /// <summary>Height in pixels as the sending app declared it, or 0.</summary>
    [SerializeOrder(15)]
    public int Height { get; set; }

    /// <summary>Content type as the sending app declared it.</summary>
    [SerializeOrder(16)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Name of the file.</summary>
    [SerializeOrder(17)]
    public string FileName { get; set; } = string.Empty;

    /// <summary>The message also has text.</summary>
    [SerializeOrder(18)]
    public bool HasText { get; set; }

    /// <summary>The same file is also held somewhere else.</summary>
    [SerializeOrder(19)]
    public bool IsAlsoElsewhere { get; set; }
}
