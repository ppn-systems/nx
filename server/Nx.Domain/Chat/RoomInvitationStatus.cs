// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Chat;

/// <summary>
/// Lifecycle status of a group or channel invitation, persisted in <c>room_invitation.status</c> (baseline schema).
/// Values must never be renumbered.
/// </summary>
public enum RoomInvitationStatus : short
{
    /// <summary>Awaiting invitee decision.</summary>
    Pending = 1,

    /// <summary>Accepted by the invitee.</summary>
    Accepted = 2,

    /// <summary>Declined by the invitee.</summary>
    Rejected = 3,

    /// <summary>Cancelled by the inviter.</summary>
    Cancelled = 4,
}
