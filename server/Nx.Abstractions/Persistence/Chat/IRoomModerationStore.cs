// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>
/// Segregated persistence port for room member roster, member roles, room profile, room management policies, and room deletion.
/// </summary>
public interface IRoomModerationStore
{
    /// <summary>Lists members of <paramref name="roomId"/> inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomMemberSummaryRecord>> ListRoomMemberSummariesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Removes <paramref name="targetMemberId"/> from <paramref name="roomId"/> and decrements member count.</summary>
    /// <remarks>Removing cancels the member's pending invitation to the room in the same transaction; its id is returned, else empty.</remarks>
    Task<(bool Removed, RoomInvitationId CancelledInvitationId)> RemoveRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        CancellationToken ct = default);

    /// <summary>Updates <paramref name="targetMemberId"/>'s role inside <paramref name="roomId"/>.</summary>
    Task<bool> SetRoomMemberRoleAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default);

    /// <summary>
    /// Updates name, topic and picture of a room; a <see langword="null"/> <paramref name="avatarObjectId"/> keeps the picture.
    /// Returns <see cref="OpStatus.Invalid"/> and changes nothing when a new picture is no longer a committed room picture, and
    /// <see cref="OpStatus.NotFound"/> when the room cannot be edited.
    /// </summary>
    Task<(OpStatus Status, RoomRecord? Room)> UpdateRoomProfileAsync(
        OrganizationId organizationId,
        RoomId roomId,
        string name,
        string? topic,
        StorageObjectId? avatarObjectId,
        CancellationToken ct = default);

    /// <summary>Updates room member permissions, highlight policy, new-member history policy, and disappearing message seconds.</summary>
    Task<RoomRecord?> UpdateRoomManagementAsync(
        OrganizationId organizationId,
        RoomId roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default);

    /// <summary>Sets the room's "block sharing" flag; <see langword="null"/> when the room is absent or archived.</summary>
    Task<RoomRecord?> SetRoomSharingBlockedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        bool isBlocked,
        CancellationToken ct = default);

    /// <summary>Archives/deletes a room and returns the former member IDs for fan-out notification.</summary>
    Task<IReadOnlyList<MemberId>> DeleteRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        DateTimeOffset archivedAtUtc,
        CancellationToken ct = default);
}
