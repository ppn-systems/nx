// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;
using Nx.Contracts.Identity;
using Nx.Domain.Identity;

namespace Nx.Domain.Chat;

/// <summary>
/// Pure domain RBAC evaluator combining organization <see cref="EffectivePermissionSet"/>
/// with per-room <see cref="RoomRecord"/> policies and <see cref="RoomMemberRole"/>.
/// </summary>
public static class RoomAuthorizer
{
    /// <summary>Returns true if the caller can post messages in <paramref name="room"/>.</summary>
    public static bool CanPostMessage(
        EffectivePermissionSet permissions,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);

        if (membership is null
            || !permissions.HasPermission(Permissions.ChatMessagePost))
        {
            return false;
        }

        return room.PostPolicy switch
        {
            RoomPostPolicy.AllMembers => true,
            RoomPostPolicy.ModeratorsOnly => membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner,
            _ => false,
        };
    }

    /// <summary>Returns true if the caller can use <c>@all</c> mentions in the room.</summary>
    public static bool CanMentionAll(
        EffectivePermissionSet permissions,
        RoomMemberRecord? membership,
        int memberCount,
        int largeChannelThreshold)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        if (membership is null || !permissions.HasPermission(Permissions.ChatMentionAll))
        {
            return false;
        }

        if (memberCount >= largeChannelThreshold)
        {
            return membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner;
        }

        return true;
    }

    /// <summary>
    /// Returns true if the caller can use <c>@all</c> mentions in the room, allowing org admins and owners
    /// in large channels alongside room moderators.
    /// </summary>
    public static bool CanMentionAll(
        EffectivePermissionSet permissions,
        OrganizationRole callerRole,
        RoomMemberRecord? membership,
        int memberCount,
        int largeChannelThreshold)
        => CanMentionAll(permissions, membership, memberCount, largeChannelThreshold)
            || (membership is not null && callerRole is OrganizationRole.Admin or OrganizationRole.Owner);

    /// <summary>Returns true if the caller can add members to <paramref name="room"/>.</summary>
    public static bool CanAddMembers(
        EffectivePermissionSet permissions,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);

        if (room.Kind == RoomKind.Direct || membership is null)
        {
            return false;
        }

        if (!permissions.HasPermission(Permissions.ChatRoomManageMembers))
        {
            return false;
        }

        if (room.Kind == RoomKind.PrivateChannel)
        {
            return membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner;
        }

        return true;
    }

    /// <summary>
    /// Returns true if the caller can add members to <paramref name="room"/> as either a room moderator/owner
    /// with <see cref="Permissions.ChatRoomManageMembers"/> or an org admin/owner on a public channel.
    /// </summary>
    public static bool CanAddMembers(
        EffectivePermissionSet permissions,
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? callerMembership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);

        if (room.Kind == RoomKind.Direct)
        {
            return false;
        }

        bool isRoomModerator = callerMembership is not null
            && callerMembership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
            && permissions.HasPermission(Permissions.ChatRoomManageMembers);

        bool isPublicChannelOrgAdmin = room.Kind == RoomKind.PublicChannel
            && callerRole is OrganizationRole.Admin or OrganizationRole.Owner;

        return isRoomModerator || isPublicChannelOrgAdmin;
    }
}
