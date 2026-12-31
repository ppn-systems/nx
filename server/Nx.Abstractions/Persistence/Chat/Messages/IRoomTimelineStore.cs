// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Segregated persistence port for room messages, monotonic read cursors, and delta/history queries.
/// </summary>
public interface IRoomTimelineStore
{
    /// <summary>
    /// Atomically checks idempotency, allocates the next gapless <c>room_seq</c>, inserts the message + mentions +
    /// privacy-preserving <c>notification_outbox</c> rows (only for recipients with an active push device), and commits.
    /// </summary>
    Task<ChatStoreAppendResult> AppendMessageAsync(
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Monotonically advances <c>last_read_seq</c> clamped to <c>room.last_seq</c> and recomputes <c>mention_count</c>. A mention that commits
    /// while the call waits for the member's row is counted; a message the member deleted for themselves is not.
    /// </summary>
    Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Loads authoritative room summaries and capped unread counts for <paramref name="memberId"/>, without what the member deleted for themselves.</summary>
    Task<IReadOnlyList<RoomSummaryRecord>> SyncRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns state-based delta messages (<c>mod_seq &gt; sinceModSeq</c>) up to <paramref name="limit"/>,
    /// or the newest page with <c>Limited = true</c> when more than <paramref name="limit"/> changes exist.
    /// Rows hidden for <paramref name="memberId"/> (expired, or at or below the member's cleared-before sequence) are never
    /// returned, and <c>Limited</c> counts visible rows only. A non-member gets no rows (fail closed).
    /// With a <paramref name="lowestHeldSeq"/> above 0 the ids the member hid from there up come along; more than
    /// <see cref="Contracts.Chat.Messages.S2C.SyncRoomReply.MaxHiddenMessageIds"/> of them make the answer limited.
    /// </summary>
    Task<RoomDelta> SyncRoomDeltaAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long sinceModSeq,
        int limit,
        long lowestHeldSeq = 0,
        CancellationToken ct = default);

    /// <summary>
    /// Returns an older keyset page of messages strictly before <paramref name="beforeRoomSeq"/> in ascending sequence order.
    /// Rows hidden for <paramref name="memberId"/> (expired or cleared) are never returned and <c>HasMore</c> counts visible rows only.
    /// </summary>
    Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// As <see cref="GetRoomHistoryBeforeAsync"/>, below the sequence of <paramref name="messageId"/> plus
    /// <paramref name="lead"/>, which is returned as <c>BeforeRoomSeq</c>. A message that is not in that room of that
    /// organization, or is hidden for <paramref name="memberId"/> (cleared, deleted for themselves or expired), gives no
    /// rows and bound 0. One round trip to find and read.
    /// </summary>
    Task<(long BeforeRoomSeq, bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryAroundAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        MessageId messageId,
        int lead,
        int limit,
        CancellationToken ct = default);
}
