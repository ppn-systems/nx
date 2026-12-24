// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// One public channel as a member who may join it sees it: no message, sequence or member list.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PublicChannelWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static PublicChannelWire Create() => new();

    /// <summary>Channel identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Channel name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Channel topic.</summary>
    [SerializeOrder(2)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Number of members.</summary>
    [SerializeOrder(3)]
    public int MemberCount { get; set; }

    /// <summary>Whether the caller is a member of the channel.</summary>
    [SerializeOrder(4)]
    public bool IsJoined { get; set; }
}
