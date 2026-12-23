// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Contracts.Chat.Administration;

/// <summary>
/// One channel as an administrator sees it: no topic, message, sender, preview or unread count.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AdministeredRoomWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static AdministeredRoomWire Create() => new();

    /// <summary>Channel identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Public or private channel.</summary>
    [SerializeOrder(1)]
    public RoomKind Kind { get; set; } = RoomKind.PublicChannel;

    /// <summary>Channel name.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Number of members.</summary>
    [SerializeOrder(3)]
    public int MemberCount { get; set; }

    /// <summary>Number of owners whose account is active.</summary>
    [SerializeOrder(4)]
    public int OwnerCount { get; set; }

    /// <summary>Names of the first active owners.</summary>
    [SerializeOrder(5)]
    public string[] OwnerNames { get; set; } = [];

    /// <summary>UTC midnight of the day of the last member message, or of creation when there is none.</summary>
    [SerializeOrder(6)]
    public long LastActivityDayUnixMs { get; set; }

    /// <summary>Creation time.</summary>
    [SerializeOrder(7)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Whether the channel is closed.</summary>
    [SerializeOrder(8)]
    public bool IsClosed { get; set; }

    /// <summary>Whether an organization unit manages the members (auto-group).</summary>
    [SerializeOrder(9)]
    public bool IsManaged { get; set; }

    /// <summary>Whether the channel is under legal hold.</summary>
    [SerializeOrder(10)]
    public bool HasLegalHold { get; set; }

    /// <summary>Whether the caller is a member of the channel.</summary>
    [SerializeOrder(11)]
    public bool IsCallerMember { get; set; }
}
