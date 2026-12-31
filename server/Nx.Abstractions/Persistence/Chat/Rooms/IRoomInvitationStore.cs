// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>What <see cref="IRoomInvitationStore.CreateRoomInvitationAsync"/> did.</summary>
public enum RoomInvitationCreateStatus
{
    /// <summary>A pending invitation was written.</summary>
    Created,

    /// <summary>Nothing was written: the invitee already has a pending invitation to the room.</summary>
    AlreadyInvited,

    /// <summary>Nothing was written: the invitee is a member of the room.</summary>
    AlreadyMember,

    /// <summary>Nothing was written: the room is archived.</summary>
    RoomArchived,

    /// <summary>Nothing was written: the organization has no such room.</summary>
    RoomNotFound,
}

/// <summary>
/// Organization-isolated persistence port for group and channel invitations.
/// </summary>
public interface IRoomInvitationStore
{
    /// <summary>Lists pending group or channel invitations addressed to <paramref name="inviteeId"/>.</summary>
    Task<IReadOnlyList<RoomInvitationRecord>> ListPendingRoomInvitationsAsync(
        OrganizationId organizationId,
        MemberId inviteeId,
        CancellationToken ct = default);

    /// <summary>
    /// Creates a pending group or channel invitation for <paramref name="inviteeId"/>. Room and membership are checked and
    /// the row written in one transaction under the room row lock. The returned id is empty unless the status is
    /// <see cref="RoomInvitationCreateStatus.Created"/>.
    /// </summary>
    Task<(RoomInvitationCreateStatus Status, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId candidateInvitationId,
        RoomId roomId,
        MemberId inviterId,
        MemberId inviteeId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Accepts or declines a pending group or channel invitation addressed to <paramref name="inviteeId"/>.
    /// Use <see cref="AcceptRoomInvitationAsync"/> to accept; this method does not join the room and exists for declining.
    /// </summary>
    Task<(bool Updated, RoomId RoomId, MemberId InviterId)> RespondRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId invitationId,
        MemberId inviteeId,
        bool accept,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Accepts a pending invitation and joins the room in a single transaction: locks the room, requires it not archived,
    /// marks the invitation <c>Accepted</c>, inserts the invitee as <c>Member</c>, increments the member count only when
    /// inserted, and commits once.
    /// </summary>
    Task<RoomInvitationAcceptResult> AcceptRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId invitationId,
        MemberId inviteeId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
