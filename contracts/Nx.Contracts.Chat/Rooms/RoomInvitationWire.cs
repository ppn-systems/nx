// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Packable wire representation of a pending group or channel invitation.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomInvitationWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoomInvitationWire Create() => new();

    /// <summary>Unique invitation identifier.</summary>
    [SerializeOrder(0)]
    public Guid InvitationId { get; set; }

    /// <summary>Target group or channel identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Target group or channel display name.</summary>
    [SerializeOrder(2)]
    public string RoomName { get; set; } = string.Empty;

    /// <summary>Current member count of the target room.</summary>
    [SerializeOrder(3)]
    public int MemberCount { get; set; }

    /// <summary>Inviter member identifier.</summary>
    [SerializeOrder(4)]
    public Guid InviterMemberId { get; set; }

    /// <summary>Inviter display name.</summary>
    [SerializeOrder(5)]
    public string InviterDisplayName { get; set; } = string.Empty;

    /// <summary>UTC Unix milliseconds when the invitation was sent.</summary>
    [SerializeOrder(6)]
    public long CreatedAtUnixMs { get; set; }
}
