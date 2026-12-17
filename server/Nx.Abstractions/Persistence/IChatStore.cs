// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Persistence port for organization-isolated internal chat rooms, memberships, messages, read cursors, and push outbox.
/// Every operation requires <see cref="OrganizationId"/> as its first parameter.
/// </summary>
public interface IChatStore
{
    /// <summary>Gets a room strictly inside <paramref name="organizationId"/>.</summary>
    Task<RoomRecord?> GetRoomAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct = default);

    /// <summary>Gets a room membership record strictly inside <paramref name="organizationId"/>.</summary>
    Task<RoomMemberRecord?> GetRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>Lists all members of <paramref name="roomId"/> inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Lists all room identifiers that <paramref name="memberId"/> belongs to inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomId>> ListMemberRoomIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Opens the existing 1-1 direct room for <c>(directLow, directHigh)</c> or atomically creates it with both memberships.
    /// </summary>
    Task<(RoomRecord Room, bool Created)> OpenOrCreateDirectRoomAsync(
        OrganizationId organizationId,
        RoomId candidateRoomId,
        MemberId callerId,
        MemberId peerId,
        MemberId directLow,
        MemberId directHigh,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel and its initial memberships atomically.</summary>
    Task<RoomRecord> CreateChannelAsync(
        OrganizationId organizationId,
        RoomRecord room,
        IReadOnlyList<RoomMemberRecord> initialMembers,
        CancellationToken ct = default);

    /// <summary>Adds <paramref name="memberId"/> to a public channel if not already a member.</summary>
    Task<(bool Joined, int MetadataVersion)> JoinPublicChannelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Adds any non-member entries from <paramref name="memberIds"/> to <paramref name="roomId"/> and returns the newly added IDs.</summary>
    Task<IReadOnlyList<MemberId>> AddRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Removes <paramref name="memberId"/> from <paramref name="roomId"/> and decrements <c>member_count</c>.</summary>
    Task<bool> LeaveRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically checks idempotency, allocates the next gapless <c>room_seq</c>, inserts the message + mentions +
    /// privacy-preserving <c>notification_outbox</c> rows, and commits.
    /// </summary>
    Task<ChatStoreAppendResult> AppendMessageAsync(
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        Func<Guid> outboxIdFactory,
        CancellationToken ct = default);

    /// <summary>
    /// Monotonically advances <c>last_read_seq</c> clamped to <c>room.last_seq</c> and recomputes <c>mention_count</c>.
    /// </summary>
    Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Loads authoritative room summaries and capped unread counts for <paramref name="memberId"/>.</summary>
    Task<IReadOnlyList<RoomSummaryRecord>> SyncRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns state-based delta messages (<c>mod_seq &gt; sinceModSeq</c>) up to <paramref name="limit"/>,
    /// or the newest page with <c>Limited = true</c> when more than <paramref name="limit"/> changes exist.
    /// </summary>
    Task<(long HeadSeq, bool Limited, IReadOnlyList<MessageRecord> Messages)> SyncRoomDeltaAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Returns an older keyset page of messages strictly before <paramref name="beforeRoomSeq"/> in ascending sequence order.</summary>
    Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists pending privacy-preserving notification outbox rows strictly inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<NotificationOutboxEntry>> ListNotificationOutboxAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default);
}
