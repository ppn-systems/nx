// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common;

/// <summary>
/// Pure, dependency-free rule deciding who may change room settings. Evaluated by the server
/// (<c>RoomAuthorizer.CanManageRoomSettings</c>) and by the client so both sides agree.
/// </summary>
public static class RoomSettingsAccess
{
    /// <summary>
    /// Returns true when the caller may manage room settings.
    /// Direct rooms: any member. Other rooms: a room Owner/Moderator who is a member, or an organization Admin/Owner
    /// (no membership required).
    /// </summary>
    /// <param name="isDirectRoom">The room is a one-to-one direct room.</param>
    /// <param name="isRoomMember">The caller is a member of the room.</param>
    /// <param name="isRoomModeratorOrOwner">The caller's room membership role is Moderator or Owner.</param>
    /// <param name="isOrganizationAdminOrOwner">The caller is an organization Admin or Owner (server-computed).</param>
    public static bool CanManage(
        bool isDirectRoom,
        bool isRoomMember,
        bool isRoomModeratorOrOwner,
        bool isOrganizationAdminOrOwner)
    {
        if (isDirectRoom)
        {
            return isRoomMember;
        }

        return (isRoomMember && isRoomModeratorOrOwner) || isOrganizationAdminOrOwner;
    }
}
