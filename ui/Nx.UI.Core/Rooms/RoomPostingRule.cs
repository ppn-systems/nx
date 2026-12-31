// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Core.Rooms;

/// <summary>
/// Whether the signed-in member may post in a room, for what the client offers. It mirrors the room part (kind, role,
/// <see cref="RoomMemberPermissions.SendMessages"/>) of the server's <c>RoomAuthorizer.CanPostUnderRoomPolicy</c>;
/// the server stays authoritative and checks every request again.
/// </summary>
public static class RoomPostingRule
{
    /// <summary>True unless a plain member of a group or channel has had sending switched off.</summary>
    public static bool MayPost(ConversationKind kind, RoomMemberRole role, RoomMemberPermissions permissions)
        => kind == ConversationKind.Direct
            || role != RoomMemberRole.Member
            || permissions.HasFlag(RoomMemberPermissions.SendMessages);

    /// <summary>The rule for <paramref name="room"/>. Nobody posts in a closed room; a customer conversation has no such switch.</summary>
    public static bool MayPost(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.Section == WorkspaceSection.Omnichannel
            || room.ExternalChannel is not null
            || (!room.IsClosed && MayPost(room.Kind, room.MyRole, room.MemberPermissions));
    }
}
