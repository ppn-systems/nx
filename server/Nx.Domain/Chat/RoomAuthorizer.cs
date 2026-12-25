// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identity;

namespace Nx.Domain.Chat;

/// <summary>
/// Pure domain RBAC evaluator combining organization <see cref="EffectivePermissionSet"/>
/// with per-room <see cref="RoomRecord"/> policies and <see cref="RoomMemberRole"/>.
/// </summary>
public static class RoomAuthorizer
{
    /// <summary>
    /// Room-level part of the post rule, re-run by the store under the room row lock so a
    /// concurrent demotion is honoured. Organization permissions are checked by the caller.
    /// </summary>
    public static bool CanPostUnderRoomPolicy(
        RoomKind roomKind,
        RoomPostPolicy postPolicy,
        RoomMemberPermissions memberPermissions,
        RoomMemberRole role)
    {
        if (roomKind != RoomKind.Direct
            && role == RoomMemberRole.Member
            && !memberPermissions.HasFlag(RoomMemberPermissions.SendMessages))
        {
            return false;
        }

        return postPolicy switch
        {
            RoomPostPolicy.AllMembers => true,
            RoomPostPolicy.ModeratorsOnly => role is RoomMemberRole.Moderator or RoomMemberRole.Owner,
            _ => false,
        };
    }

    /// <summary>Returns true if the caller can post messages in <paramref name="room"/>.</summary>
    public static bool CanPostMessage(
        EffectivePermissionSet permissions,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);

        if (membership is null
            || room.ClosedAt is not null
            || !permissions.HasPermission(Permissions.ChatMessagePost))
        {
            return false;
        }

        return CanPostUnderRoomPolicy(room.Kind, room.PostPolicy, room.MemberPermissions, membership.Role);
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
    /// Returns true if the caller can use <c>@all</c> mentions in the room, allowing organization admins and owners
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

    /// <summary>
    /// Returns true if the caller can add members to <paramref name="room"/> as either a room moderator/owner
    /// with <see cref="Permissions.ChatRoomManageMembers"/> or an organization admin/owner on a public channel.
    /// </summary>
    public static bool CanAddMembers(
        EffectivePermissionSet permissions,
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? callerMembership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);

        if (room.Kind == RoomKind.Direct || room.ManagedSource is not null)
        {
            return false;
        }

        bool isRoomModerator = callerMembership is not null
            && callerMembership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
            && permissions.HasPermission(Permissions.ChatRoomManageMembers);

        bool isPublicChannelOrganizationAdmin = room.Kind == RoomKind.PublicChannel
            && callerRole is OrganizationRole.Admin or OrganizationRole.Owner;

        return isRoomModerator || isPublicChannelOrganizationAdmin;
    }

    /// <summary>
    /// Resolves the access decision for adding members to <paramref name="room"/>. A caller who is not a
    /// member of a private channel receives <see cref="OpStatus.NotFound"/> (even organization admins) so the channel's
    /// existence is not disclosed; direct rooms are <see cref="OpStatus.Invalid"/>; archived rooms and callers
    /// failing <see cref="CanAddMembers"/> are <see cref="OpStatus.Forbidden"/>.
    /// </summary>
    public static OpStatus ResolveAddMembersAccess(
        EffectivePermissionSet permissions,
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? callerMembership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);

        if (room.Kind == RoomKind.PrivateChannel && callerMembership is null)
        {
            return OpStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (room.ClosedAt is not null)
        {
            return OpStatus.Forbidden;
        }

        if (!CanAddMembers(permissions, callerRole, room, callerMembership))
        {
            return OpStatus.Forbidden;
        }

        return OpStatus.Ok;
    }

    /// <summary>Returns true if the caller can rename the room or change its avatar.</summary>
    public static bool CanEditRoomProfile(
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.Kind == RoomKind.Direct || room.ClosedAt is not null || membership is null)
        {
            return false;
        }

        if (membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
            || callerRole is OrganizationRole.Admin or OrganizationRole.Owner)
        {
            return true;
        }

        return room.MemberPermissions.HasFlag(RoomMemberPermissions.ChangeNameAndAvatar);
    }

    /// <summary>Returns true if the caller can manage room settings (permissions, disappearing interval, delete).</summary>
    public static bool CanManageRoomSettings(
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(room);
        bool isRoomMember = membership is not null;
        bool isModeratorOrOwner = membership?.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner;
        bool isOrganizationAdminOrOwner = callerRole is OrganizationRole.Admin or OrganizationRole.Owner;
        return room.ClosedAt is null && RoomSettingsAccess.CanManage(room.Kind == RoomKind.Direct, isRoomMember, isModeratorOrOwner, isOrganizationAdminOrOwner);
    }

    /// <summary>Returns true if the caller can pin or unpin messages in <paramref name="room"/>.</summary>
    public static bool CanPinMessages(
        EffectivePermissionSet permissions,
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);
        if (membership is null || room.ClosedAt is not null || !permissions.HasPermission(Permissions.ChatMessagePin))
        {
            return false;
        }

        if (room.Kind == RoomKind.Direct
            || membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
            || callerRole is OrganizationRole.Admin or OrganizationRole.Owner)
        {
            return true;
        }

        return room.MemberPermissions.HasFlag(RoomMemberPermissions.PinMessagesAndNotes);
    }

    /// <summary>
    /// Returns true if the caller can recall messages written by other members of <paramref name="room"/>:
    /// room membership, <see cref="Permissions.ChatMessageDeleteAny"/>, and room moderator/owner or organization admin/owner.
    /// A direct room never grants removal of the peer's message.
    /// </summary>
    public static bool CanRemoveOthersMessages(
        EffectivePermissionSet permissions,
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);
        if (membership is null || room.Kind == RoomKind.Direct || !permissions.HasPermission(Permissions.ChatMessageDeleteAny))
        {
            return false;
        }

        return membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
            || callerRole is OrganizationRole.Admin or OrganizationRole.Owner;
    }

    /// <summary>Returns true if the caller can create or edit notes/reminders on the room board.</summary>
    public static bool CanManageBoardItems(
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? membership)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (membership is null || room.ClosedAt is not null)
        {
            return false;
        }

        if (room.Kind == RoomKind.Direct
            || membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
            || callerRole is OrganizationRole.Admin or OrganizationRole.Owner)
        {
            return true;
        }

        return room.MemberPermissions.HasFlag(RoomMemberPermissions.CreateNotesAndReminders);
    }

    /// <summary>
    /// Returns true if the caller can create, change or delete a reminder, on top of
    /// <see cref="CanManageBoardItems"/>. A reminder alerts the whole room, so a room at or above
    /// <paramref name="largeChannelThreshold"/> keeps it for the same people as <c>@all</c>.
    /// </summary>
    public static bool CanManageReminders(
        OrganizationRole callerRole,
        RoomMemberRecord? membership,
        int memberCount,
        int largeChannelThreshold)
        => membership is not null
            && (memberCount < largeChannelThreshold
                || membership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
                || callerRole is OrganizationRole.Admin or OrganizationRole.Owner);

    /// <summary>Returns true if the caller can remove <paramref name="targetMembership"/> from <paramref name="room"/>.</summary>
    public static bool CanRemoveMember(
        EffectivePermissionSet permissions,
        OrganizationRole callerOrganizationRole,
        RoomRecord room,
        RoomMemberRecord? callerMembership,
        RoomMemberRecord targetMembership)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(targetMembership);

        if (room.Kind == RoomKind.Direct || room.ManagedSource is not null || targetMembership.Role == RoomMemberRole.Owner)
        {
            return false;
        }

        bool isRoomModerator = callerMembership is not null
            && callerMembership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner
            && permissions.HasPermission(Permissions.ChatRoomManageMembers);

        bool isOrganizationAdmin = callerOrganizationRole is OrganizationRole.Admin or OrganizationRole.Owner;
        if (!isRoomModerator && !isOrganizationAdmin)
        {
            return false;
        }

        return isOrganizationAdmin
            || callerMembership is { Role: RoomMemberRole.Owner }
            || targetMembership.Role == RoomMemberRole.Member;
    }

    /// <summary>Returns true if the caller can change <paramref name="targetMembership"/>'s role to <paramref name="newRole"/>.</summary>
    public static bool CanSetMemberRole(
        OrganizationRole callerOrganizationRole,
        RoomRecord room,
        RoomMemberRecord? callerMembership,
        RoomMemberRecord targetMembership,
        RoomMemberRole newRole)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(targetMembership);

        if (room.Kind == RoomKind.Direct
            || room.ManagedSource is not null
            || newRole is not (RoomMemberRole.Member or RoomMemberRole.Moderator)
            || targetMembership.Role == RoomMemberRole.Owner)
        {
            return false;
        }

        return (callerMembership is not null && callerMembership.Role == RoomMemberRole.Owner)
            || callerOrganizationRole is OrganizationRole.Admin or OrganizationRole.Owner;
    }

    /// <summary>Returns true if the caller can delete/archive <paramref name="room"/>.</summary>
    public static bool CanDeleteRoom(
        OrganizationRole callerOrganizationRole,
        RoomRecord room,
        RoomMemberRecord? callerMembership)
    {
        ArgumentNullException.ThrowIfNull(room);
        // Deleting cannot be undone, so a closed room is reopened first.
        if (room.Kind == RoomKind.Direct || room.ManagedSource is not null || room.ClosedAt is not null)
        {
            return false;
        }

        return (callerMembership is not null && callerMembership.Role == RoomMemberRole.Owner)
            || callerOrganizationRole is OrganizationRole.Admin or OrganizationRole.Owner;
    }

    /// <summary>
    /// Decides whether the caller may clear the history of <paramref name="room"/> for every member up to
    /// <paramref name="upToRoomSeq"/>: the owner of the room, or an organization administrator or owner. A direct room never,
    /// since one person must not take the other's copy away; a closed room never. A sequence the room has not reached is
    /// <see cref="OpStatus.Invalid"/>.
    /// </summary>
    public static OpStatus ResolveClearHistoryForEveryone(
        OrganizationRole callerRole,
        RoomRecord room,
        RoomMemberRecord? membership,
        long upToRoomSeq)
    {
        ArgumentNullException.ThrowIfNull(room);
        bool isOrganizationAdmin = callerRole is OrganizationRole.Admin or OrganizationRole.Owner;
        // Somebody outside a direct room must not even learn that it exists.
        if (membership is null && (room.Kind == RoomKind.Direct || !isOrganizationAdmin))
        {
            return ChatDomainPolicy.ResolveNonMemberStatus(room.Kind);
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (room.ClosedAt is not null || (!isOrganizationAdmin && membership?.Role != RoomMemberRole.Owner))
        {
            return OpStatus.Forbidden;
        }

        return upToRoomSeq < 0 || upToRoomSeq > room.LastSeq ? OpStatus.Invalid : OpStatus.Ok;
    }

    /// <summary>
    /// Returns true if the caller may end a poll: its author; in a group also a moderator or owner of it, or an organization
    /// administrator who is a member. A direct room leaves it to the author.
    /// </summary>
    public static bool CanClosePoll(RoomKind roomKind, RoomMemberRole? membershipRole, OrganizationRole callerRole, bool isAuthor)
    {
        if (membershipRole is not { } role)
        {
            return false;
        }

        return isAuthor
            || (roomKind != RoomKind.Direct
                && (role is RoomMemberRole.Moderator or RoomMemberRole.Owner
                    || callerRole is OrganizationRole.Admin or OrganizationRole.Owner));
    }

    /// <summary>Returns true when <paramref name="permissions"/> explicitly hold the audited oversee read permission.</summary>
    public static bool CanOversee(EffectivePermissionSet permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return permissions.HasPermission(Permissions.ComplianceOverseeRead);
    }
}
