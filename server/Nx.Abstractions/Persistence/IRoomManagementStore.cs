// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Segregated persistence port for room member roster, room management policies, preferences, history clearing, pinning, search, mutual groups, and room board items.
/// </summary>
public interface IRoomManagementStore
{
    /// <summary>Lists members of <paramref name="roomId"/> inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomMemberSummaryRecord>> ListRoomMemberSummariesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Removes <paramref name="targetMemberId"/> from <paramref name="roomId"/> and decrements member count.</summary>
    Task<bool> RemoveRoomMemberAsync(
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

    /// <summary>Updates room name, topic, and optional S3 avatar object identifier.</summary>
    Task<RoomRecord?> UpdateRoomProfileAsync(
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

    /// <summary>Archives/deletes a room and returns the former member IDs for fan-out notification.</summary>
    Task<IReadOnlyList<MemberId>> DeleteRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        DateTimeOffset archivedAtUtc,
        CancellationToken ct = default);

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

    /// <summary>Advances the caller's <c>cleared_before_seq</c> cursor inside <paramref name="roomId"/>.</summary>
    Task<bool> ClearRoomHistoryAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Pins or unpins a message in <paramref name="roomId"/> and allocates a new <c>mod_seq</c>.</summary>
    Task<MessageRecord?> SetMessagePinnedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool isPinned,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Searches non-recalled, non-expired messages inside <paramref name="roomId"/> visible to <paramref name="memberId"/>.</summary>
    Task<IReadOnlyList<MessageRecord>> SearchRoomMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists active groups/channels shared by both <paramref name="callerId"/> and <paramref name="peerId"/>.</summary>
    Task<IReadOnlyList<RoomSummaryRecord>> ListMutualGroupsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        MemberId peerId,
        CancellationToken ct = default);

    /// <summary>Lists board notes and reminders for <paramref name="roomId"/>.</summary>
    Task<IReadOnlyList<RoomBoardItemRecord>> ListRoomBoardItemsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Creates or updates a board note or reminder in <see cref="RoomBoardItemRecord.RoomId"/>.</summary>
    Task<RoomBoardItemRecord?> UpsertRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default);

    /// <summary>Deletes a board note or reminder from <paramref name="roomId"/>.</summary>
    Task<bool> DeleteRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default);
}
