// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>What clearing a room's history for everyone did.</summary>
/// <param name="Status">The result of the rule under the lock.</param>
/// <param name="Members">Every member of the room, when something changed.</param>
/// <param name="Event">The committed system message; <see langword="null"/> when nothing changed.</param>
public sealed record ClearedForEveryone(OpStatus Status, IReadOnlyList<MemberId> Members, MessageRecord? Event);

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

    /// <summary>
    /// Archives/deletes a room, writes the audit row of <paramref name="actorId"/> in the same transaction, and returns the former
    /// member IDs for fan-out notification.
    /// </summary>
    Task<IReadOnlyList<MemberId>> DeleteRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        DateTimeOffset archivedAtUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Clears the history of a room for every member up to <paramref name="upToRoomSeq"/> in one transaction: the history floor and
    /// every member's cleared position rise and never fall, mention counts are recomputed, and a system message and the audit row
    /// are written. The rule of who may do it is evaluated again under the room's row lock. A call that changes nothing writes
    /// nothing and has no <see cref="ClearedForEveryone.Event"/>.
    /// </summary>
    Task<ClearedForEveryone> ClearHistoryForEveryoneAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        OrganizationRole actorRole,
        long upToRoomSeq,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
