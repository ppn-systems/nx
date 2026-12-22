// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>Result of atomically accepting a room invitation and joining the room.</summary>
public sealed record RoomInvitationAcceptResult
{
    /// <summary>Gets the singleton result for a missing or already answered invitation.</summary>
    public static RoomInvitationAcceptResult NotFound { get; } = new() { Status = RoomInvitationAcceptStatus.NotFound };

    /// <summary>Gets the singleton result for an archived or missing room.</summary>
    public static RoomInvitationAcceptResult RoomUnavailable { get; } = new() { Status = RoomInvitationAcceptStatus.RoomUnavailable };

    /// <summary>Gets the outcome status.</summary>
    public required RoomInvitationAcceptStatus Status { get; init; }

    /// <summary>Gets the invitation's room. Meaningful only when <see cref="Status"/> is <c>Accepted</c>.</summary>
    public RoomId RoomId { get; init; } = RoomId.Empty;

    /// <summary>Gets the inviter. Meaningful only when <see cref="Status"/> is <c>Accepted</c>.</summary>
    public MemberId InviterId { get; init; } = MemberId.Empty;

    /// <summary>Gets a value indicating whether the invitee was newly added (false when already a member).</summary>
    public bool MemberAdded { get; init; }

    /// <summary>Gets the room <c>last_seq</c> read under the room lock (the new member's joined sequence).</summary>
    public long RoomLastSeq { get; init; }

    /// <summary>Gets the room metadata version read under the room lock.</summary>
    public int RoomMetadataVersion { get; init; }

    /// <summary>Gets a value indicating whether new members may see earlier history.</summary>
    public bool AllowNewMemberHistory { get; init; }
}
