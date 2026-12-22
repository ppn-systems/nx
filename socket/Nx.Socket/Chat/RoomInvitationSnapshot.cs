// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat;

/// <summary>
/// Client snapshot of a pending group or channel invitation.
/// </summary>
public sealed record RoomInvitationSnapshot(
    Guid InvitationId,
    Guid RoomId,
    string RoomName,
    Guid RoomAvatarObjectId,
    int MemberCount,
    Guid InviterMemberId,
    string InviterDisplayName,
    long CreatedAtUnixMs);
