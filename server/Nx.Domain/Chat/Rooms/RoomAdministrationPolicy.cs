// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Domain.Chat.Rooms;

/// <summary>
/// What an organization administrator holding <see cref="Permissions.ChatRoomAdminister"/> may do to a channel they
/// need not belong to. It sits beside <see cref="RoomAuthorizer"/>, which decides what a room's own members may do.
/// The one rule above the others: nothing here ever lets the administrator into a room's messages.
/// </summary>
public static class RoomAdministrationPolicy
{
    /// <summary>Days without a member message after which a room counts as inactive.</summary>
    public const int InactiveAfterDays = 90;

    /// <summary>Returns true when <paramref name="permissions"/> hold the administration permission.</summary>
    public static bool CanAdminister(EffectivePermissionSet permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return permissions.HasPermission(Permissions.ChatRoomAdminister);
    }

    /// <summary>
    /// Whether the room exists for administration at all. A direct room is never disclosed, so it answers like a room
    /// that does not exist, and so does an archived (deleted) one.
    /// </summary>
    public static OpStatus ResolveRoom(RoomRecord? room)
        => room is null || room.Kind == RoomKind.Direct || room.ArchivedAt is not null ? OpStatus.NotFound : OpStatus.Ok;

    /// <summary>
    /// Appointing an owner or making one a plain member. Nobody appoints themselves into a room they are not in; an
    /// organization unit's room is changed in the unit.
    /// </summary>
    public static OpStatus ResolveSetRole(RoomRecord? room, RoomMemberRecord? target, RoomMemberRole role)
    {
        if (role is not (RoomMemberRole.Owner or RoomMemberRole.Member))
        {
            return OpStatus.Invalid;
        }

        OpStatus access = ResolveRoom(room);
        if (access != OpStatus.Ok)
        {
            return access;
        }

        ArgumentNullException.ThrowIfNull(room);

        if (room.ManagedSource is not null)
        {
            return OpStatus.Forbidden;
        }

        return target is null ? OpStatus.NotFound : OpStatus.Ok;
    }

    /// <summary>
    /// Adding members. The caller is never among them: an administrator does not let themselves into a room.
    /// </summary>
    public static OpStatus ResolveAddMembers(RoomRecord? room, MemberId callerId, ReadOnlySpan<MemberId> memberIds)
    {
        OpStatus access = ResolveRoom(room);
        if (access != OpStatus.Ok)
        {
            return access;
        }

        ArgumentNullException.ThrowIfNull(room);

        if (room.ManagedSource is not null || room.ClosedAt is not null)
        {
            return OpStatus.Forbidden;
        }

        foreach (MemberId memberId in memberIds)
        {
            if (memberId == callerId)
            {
                return OpStatus.Forbidden;
            }
        }

        return OpStatus.Ok;
    }

    /// <summary>Removing a member, an owner included. Leaving is the caller's own action, not this one.</summary>
    public static OpStatus ResolveRemoveMember(RoomRecord? room, MemberId callerId, MemberId targetId)
    {
        if (targetId == callerId)
        {
            return OpStatus.Invalid;
        }

        OpStatus access = ResolveRoom(room);
        if (access != OpStatus.Ok)
        {
            return access;
        }

        ArgumentNullException.ThrowIfNull(room);
        return room.ManagedSource is not null ? OpStatus.Forbidden : OpStatus.Ok;
    }

    /// <summary>Closing and reopening. A legal hold does not stop either: closing deletes nothing.</summary>
    public static OpStatus ResolveSetClosed(RoomRecord? room)
    {
        OpStatus access = ResolveRoom(room);
        if (access != OpStatus.Ok)
        {
            return access;
        }

        ArgumentNullException.ThrowIfNull(room);
        return room.ManagedSource is not null ? OpStatus.Forbidden : OpStatus.Ok;
    }

    /// <summary>
    /// Whether asking for <paramref name="requested"/> changes anything: demotion is for owners only, so a moderator
    /// asked to be a plain member keeps their role.
    /// </summary>
    public static bool ChangesRole(RoomMemberRole current, RoomMemberRole requested)
        => requested == RoomMemberRole.Owner ? current != RoomMemberRole.Owner : current == RoomMemberRole.Owner;

    /// <summary>
    /// Whether an administrator's add or appointment raises the room's history floor: in a private channel, whatever the
    /// room's setting for new members says. Everybody who joins afterwards, by any path, reads from there on only.
    /// </summary>
    public static bool RaisesHistoryFloor(RoomRecord room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.Kind == RoomKind.PrivateChannel;
    }
}
