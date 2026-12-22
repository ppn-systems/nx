// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Core chat room lifecycle, messaging, sync, history, and realtime subscription operations.
/// </summary>
public interface IChatSocketClient
{
    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    Task<OpenRoomOutcome> OpenDirectRoomAsync(
        Guid peerMemberId,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel in the authenticated member's organization.</summary>
    Task<OpenRoomOutcome> CreateChannelAsync(
        RoomKind kind,
        string name,
        string topic = "",
        RoomPostPolicy postPolicy = RoomPostPolicy.AllMembers,
        Guid[]? initialMemberIds = null,
        CancellationToken ct = default);

    /// <summary>Joins a public channel in the authenticated member's organization.</summary>
    Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Adds organization members to a channel.</summary>
    Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        Guid[] memberIds,
        CancellationToken ct = default);

    /// <summary>Leaves a non-managed channel.</summary>
    Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Sends a message (or inline quote-reply) idempotently to a room.</summary>
    Task<SendMessageOutcome> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        Guid? replyToMessageId = null,
        Guid[]? mentionIds = null,
        bool mentionAll = false,
        Guid? attachmentObjectId = null,
        CancellationToken ct = default);

    /// <summary>Advances the member's monotonic read cursor in a room.</summary>
    Task<OpStatus> MarkRoomReadAsync(
        Guid roomId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Synchronizes the member's authoritative room list and unread state.</summary>
    Task<SyncRoomsOutcome> SyncRoomsAsync(CancellationToken ct = default);

    /// <summary>Synchronizes state-based timeline deltas (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    Task<SyncRoomOutcome> SyncRoomAsync(
        Guid roomId,
        long sinceModSeq,
        int limit = 200,
        CancellationToken ct = default);

    /// <summary>Fetches older messages in a room strictly before <paramref name="beforeRoomSeq"/>.</summary>
    Task<RoomHistoryOutcome> GetRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited room timeline pushes.</summary>
    IDisposable SubscribeRoomTimeline(Action<ChatTimelinePush> callback);

    /// <summary>Subscribes to unsolicited room-list and read-state pushes.</summary>
    IDisposable SubscribeRoomListChanges(Action<ChatRoomListPush> callback);

    /// <summary>Announces that the caller started or stopped typing in a room (ephemeral).</summary>
    Task<OpStatus> SetTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default);

    /// <summary>Loads the other members' read positions for a room.</summary>
    Task<RoomReadStatesOutcome> GetRoomReadStatesAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited typing pushes.</summary>
    IDisposable SubscribeRoomTyping(Action<RoomTypingPush> callback);

    /// <summary>Subscribes to unsolicited read-receipt pushes.</summary>
    IDisposable SubscribeRoomReadReceipts(Action<RoomReadReceiptPush> callback);
}
