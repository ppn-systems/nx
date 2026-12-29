// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Contracts.Chat.Oversee;

/// <summary>
/// Packable wire summary of a non-member channel listed in read-only oversee mode.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OverseeRoomWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OverseeRoomWire Create() => new();

    /// <summary>Unique room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Room kind (public or private channel).</summary>
    [SerializeOrder(1)]
    public RoomKind Kind { get; set; } = RoomKind.PublicChannel;

    /// <summary>Channel name.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Channel topic, or empty when unset.</summary>
    [SerializeOrder(3)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Current head sequence of the room timeline.</summary>
    [SerializeOrder(4)]
    public long LastSeq { get; set; }

    /// <summary>Current member count in the room.</summary>
    [SerializeOrder(5)]
    public int MemberCount { get; set; }

    /// <summary>Whether the channel was deleted; it stays readable for oversee.</summary>
    [SerializeOrder(6)]
    public bool IsDeleted { get; set; }
}
