// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>A pending room invitation that a membership write settled or cancelled, reported so its invitee's open list can drop it.</summary>
/// <param name="InviteeId">The invited member.</param>
/// <param name="InvitationId">The invitation that stopped being pending.</param>
public readonly record struct ClosedRoomInvitation(MemberId InviteeId, RoomInvitationId InvitationId);
