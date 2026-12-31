// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Storage;

/// <summary>Pictures of one room.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PicturePlaceWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static PicturePlaceWire Create() => new();

    /// <summary>Room.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Kind of the room.</summary>
    [SerializeOrder(1)]
    public PicturePlace Place { get; set; }

    /// <summary>Channel name, or one person of a 1-1 conversation.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The other person of a 1-1 conversation; empty for a channel.</summary>
    [SerializeOrder(3)]
    public string OtherName { get; set; } = string.Empty;

    /// <summary>The channel is archived.</summary>
    [SerializeOrder(4)]
    public bool IsArchived { get; set; }

    /// <summary>The channel is deleted.</summary>
    [SerializeOrder(5)]
    public bool IsDeleted { get; set; }

    /// <summary>Pictures.</summary>
    [SerializeOrder(6)]
    public long Count { get; set; }

    /// <summary>Stored bytes.</summary>
    [SerializeOrder(7)]
    public long SizeBytes { get; set; }
}
