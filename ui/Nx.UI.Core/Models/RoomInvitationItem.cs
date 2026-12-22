// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Models;

/// <summary>
/// Pending group or channel invitation addressed to the signed-in member.
/// </summary>
public sealed record RoomInvitationItem
{
    /// <summary>Unique invitation identifier.</summary>
    public required Guid InvitationId { get; init; }

    /// <summary>Target group or channel identifier.</summary>
    public required Guid RoomId { get; init; }

    /// <summary>Target group or channel display name.</summary>
    public required string RoomName { get; init; }

    /// <summary>Target room S3 avatar object identifier.</summary>
    public Guid RoomAvatarObjectId { get; init; }

    /// <summary>Current member count of the target room.</summary>
    public int MemberCount { get; init; }

    /// <summary>Inviter member identifier.</summary>
    public Guid InviterMemberId { get; init; }

    /// <summary>Inviter display name.</summary>
    public string InviterDisplayName { get; init; } = string.Empty;

    /// <summary>Deterministic avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; init; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }
}
