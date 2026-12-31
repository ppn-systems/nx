// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>Outcome of <see cref="IRoomInvitationStore.AcceptRoomInvitationAsync"/>.</summary>
public enum RoomInvitationAcceptStatus : byte
{
    /// <summary>No pending invitation addressed to this invitee exists in this organization.</summary>
    NotFound = 0,

    /// <summary>The invitation's room is archived or missing; nothing was changed.</summary>
    RoomUnavailable = 1,

    /// <summary>The invitation is <c>Accepted</c> and the invitee is a room member.</summary>
    Accepted = 2,
}
