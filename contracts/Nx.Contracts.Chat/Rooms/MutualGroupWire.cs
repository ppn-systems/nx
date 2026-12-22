// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Packable wire representation of a group room shared with a peer member.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MutualGroupWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static MutualGroupWire Create() => new();

    /// <summary>Room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Room kind.</summary>
    [SerializeOrder(1)]
    public RoomKind Kind { get; set; }

    /// <summary>Room display name.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Room avatar object identifier, or <see cref="Guid.Empty"/> when none.</summary>
    [SerializeOrder(3)]
    public Guid AvatarObjectId { get; set; }

    /// <summary>Number of members in the room.</summary>
    [SerializeOrder(4)]
    public int MemberCount { get; set; }
}
