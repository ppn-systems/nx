// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>One picture a member sent. It carries no text of the message, no file name and no link.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PictureWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static PictureWire Create() => new();

    /// <summary>Message that holds the picture.</summary>
    [SerializeOrder(0)]
    public Guid MessageId { get; set; }

    /// <summary>Stored object of the picture.</summary>
    [SerializeOrder(1)]
    public Guid ObjectId { get; set; }

    /// <summary>Room it was sent in.</summary>
    [SerializeOrder(2)]
    public Guid RoomId { get; set; }

    /// <summary>Kind of that room.</summary>
    [SerializeOrder(3)]
    public PicturePlace Place { get; set; }

    /// <summary>Channel name, or for a 1-1 conversation the name of the other person.</summary>
    [SerializeOrder(4)]
    public string PlaceName { get; set; } = string.Empty;

    /// <summary>The channel is archived.</summary>
    [SerializeOrder(5)]
    public bool PlaceIsArchived { get; set; }

    /// <summary>The channel is deleted.</summary>
    [SerializeOrder(6)]
    public bool PlaceIsDeleted { get; set; }

    /// <summary>Member who sent it.</summary>
    [SerializeOrder(7)]
    public Guid SenderId { get; set; }

    /// <summary>Display name of the sender.</summary>
    [SerializeOrder(8)]
    public string SenderName { get; set; } = string.Empty;

    /// <summary>The sender was erased.</summary>
    [SerializeOrder(9)]
    public bool SenderIsErased { get; set; }

    /// <summary>When it was sent.</summary>
    [SerializeOrder(10)]
    public long SentAtUnixMs { get; set; }

    /// <summary>Size of the picture.</summary>
    [SerializeOrder(11)]
    public long SizeBytes { get; set; }

    /// <summary>Width in pixels, or 0.</summary>
    [SerializeOrder(12)]
    public int Width { get; set; }

    /// <summary>Height in pixels, or 0.</summary>
    [SerializeOrder(13)]
    public int Height { get; set; }

    /// <summary>Image content type.</summary>
    [SerializeOrder(14)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>The message also has text.</summary>
    [SerializeOrder(15)]
    public bool HasText { get; set; }

    /// <summary>The same file is also held somewhere else.</summary>
    [SerializeOrder(16)]
    public bool IsAlsoElsewhere { get; set; }
}
