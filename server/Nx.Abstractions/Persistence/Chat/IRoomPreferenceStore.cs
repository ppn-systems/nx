// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>
/// Segregated persistence port for per-member room preferences, history clearing, and mutual groups.
/// </summary>
public interface IRoomPreferenceStore
{
    /// <summary>Updates the caller's personal pin, mute, and hide state for <paramref name="roomId"/>.</summary>
    Task<bool> SetRoomPreferenceAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        bool isPinned,
        DateTimeOffset? pinnedAtUtc,
        DateTimeOffset? mutedUntilUtc,
        bool isHidden,
        CancellationToken ct = default);

    /// <summary>Updates the caller's notification level for <paramref name="roomId"/>; false when the caller has no membership row.</summary>
    Task<bool> SetRoomNotifyLevelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        NotifyLevel level,
        CancellationToken ct = default);

    /// <summary>Advances the caller's <c>cleared_before_seq</c> cursor inside <paramref name="roomId"/>.</summary>
    Task<bool> ClearRoomHistoryAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>
    /// Hides <paramref name="messageId"/> for <paramref name="memberId"/> only; true when the message exists in a room the
    /// member belongs to (also when already hidden), false otherwise.
    /// </summary>
    Task<bool> HideMessageForMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        MessageId messageId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Advances <c>cleared_before_seq</c> of every listed member of <paramref name="roomId"/> to at least
    /// <paramref name="upToRoomSeq"/> in one transaction; non-members are ignored; returns the rows updated.
    /// </summary>
    Task<int> ClearRoomHistoryForMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Lists active groups/channels shared by both <paramref name="callerId"/> and <paramref name="peerId"/>.</summary>
    Task<IReadOnlyList<RoomSummaryRecord>> ListMutualGroupsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        MemberId peerId,
        CancellationToken ct = default);
}
