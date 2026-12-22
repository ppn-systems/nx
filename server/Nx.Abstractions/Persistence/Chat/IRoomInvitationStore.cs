// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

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

    /// <summary>Creates a pending group or channel invitation for <paramref name="inviteeId"/>.</summary>
    Task<(bool Created, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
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
