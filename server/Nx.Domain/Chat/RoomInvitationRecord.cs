// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Domain representation of a pending group or channel invitation.
/// </summary>
public sealed record RoomInvitationRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Unique invitation identifier.</summary>
    public required RoomInvitationId Id { get; init; }

    /// <summary>Target group or channel identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Target group or channel name.</summary>
    public required string RoomName { get; init; }

    /// <summary>Target room S3 avatar object identifier, if set.</summary>
    public StorageObjectId? RoomAvatarObjectId { get; init; }

    /// <summary>Current member count of the target room.</summary>
    public int MemberCount { get; init; }

    /// <summary>Inviter member identifier.</summary>
    public required MemberId InviterId { get; init; }

    /// <summary>Inviter display name.</summary>
    public required string InviterDisplayName { get; init; }

    /// <summary>Invitee member identifier.</summary>
    public required MemberId InviteeId { get; init; }

    /// <summary>Invitation lifecycle status.</summary>
    public RoomInvitationStatus Status { get; init; } = RoomInvitationStatus.Pending;

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }
}
