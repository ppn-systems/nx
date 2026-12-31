// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Segregated application service managing room member roster, role moderation, room profile/policies, and room archival.
/// </summary>
public interface IRoomModerationService
{
    /// <summary>Lists members of a room after verifying caller membership.</summary>
    Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members)> ListRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Removes a member from a channel/group.</summary>
    Task<OpStatus> RemoveRoomMemberAsync(
        RequestContext context,
        RoomId roomId,
        MemberId targetMemberId,
        CancellationToken ct = default);

    /// <summary>Promotes or demotes a room member's role.</summary>
    Task<OpStatus> SetRoomMemberRoleAsync(
        RequestContext context,
        RoomId roomId,
        MemberId targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default);

    /// <summary>Updates a room's name, topic, and S3 avatar object identifier.</summary>
    Task<OpStatus> UpdateRoomProfileAsync(
        RequestContext context,
        RoomId roomId,
        string name,
        string topic,
        StorageObjectId? avatarObjectId,
        CancellationToken ct = default);

    /// <summary>Updates room member permissions, highlight policy, history visibility, and disappearing interval.</summary>
    Task<OpStatus> UpdateRoomManagementAsync(
        RequestContext context,
        RoomId roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default);

    /// <summary>Turns the room's "block sharing" deterrence flag on or off (same gate as room settings).</summary>
    Task<OpStatus> SetRoomSharingBlockedAsync(
        RequestContext context,
        RoomId roomId,
        bool isBlocked,
        CancellationToken ct = default);

    /// <summary>
    /// Clears a room's history for every member up to <paramref name="upToRoomSeq"/> (in a group its owner or an organization
    /// admin, in a direct chat either of its two members; never a closed room). It cannot be undone.
    /// </summary>
    Task<OpStatus> ClearHistoryForEveryoneAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Deletes/archives a room (owner or organization admin only).</summary>
    Task<OpStatus> DeleteRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);
}
