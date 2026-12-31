// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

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

    /// <summary>
    /// Advances the caller's <c>cleared_before_seq</c> cursor inside <paramref name="roomId"/> and recounts
    /// <c>mention_count</c> above it.
    /// </summary>
    Task<HistoryHideOutcome> ClearRoomHistoryAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>
    /// Hides <paramref name="messageId"/> for <paramref name="memberId"/> only; <see cref="HistoryHideOutcome.NotFound"/>
    /// unless the message exists in a room the member belongs to.
    /// </summary>
    Task<HistoryHideOutcome> HideMessageForMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        MessageId messageId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Lists active groups/channels shared by both <paramref name="callerId"/> and <paramref name="peerId"/>.</summary>
    Task<IReadOnlyList<RoomSummaryRecord>> ListMutualGroupsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        MemberId peerId,
        CancellationToken ct = default);
}
