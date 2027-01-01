// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Messages;

namespace Nx.Socket.Chat.Abstractions;

/// <summary>Room messages: send, sync, history, search, edit, recall, reactions, pins, typing and read receipts.</summary>
public interface IChatMessageSocketClient
{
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

    /// <summary>Synchronizes state-based timeline deltas (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    /// <remarks><paramref name="lowestHeldSeq"/> is the lowest sequence held for the room, or 0: hidden ids are named from there up.</remarks>
    Task<SyncRoomOutcome> SyncRoomAsync(
        Guid roomId,
        long sinceModSeq,
        int limit = 200,
        long lowestHeldSeq = 0,
        CancellationToken ct = default);

    /// <summary>Fetches older messages in a room strictly before <paramref name="beforeRoomSeq"/>.</summary>
    Task<RoomHistoryOutcome> GetRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Fetches the page of a room that holds <paramref name="messageId"/>.</summary>
    Task<RoomHistoryOutcome> GetRoomHistoryAroundAsync(
        Guid roomId,
        Guid messageId,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited room timeline pushes.</summary>
    IDisposable SubscribeRoomTimeline(Action<ChatTimelinePush> callback);

    /// <summary>Hides one message for the caller only.</summary>
    Task<OpStatus> HideMessageForMeAsync(
        Guid roomId,
        Guid messageId,
        CancellationToken ct = default);

    /// <summary>Pins or unpins a message in a room.</summary>
    Task<OpStatus> SetMessagePinnedAsync(
        Guid roomId,
        Guid messageId,
        bool isPinned,
        CancellationToken ct = default);

    /// <summary>
    /// Searches messages inside a room, or every room the caller belongs to when <paramref name="roomId"/> is empty.
    /// <paramref name="beforeUnixMs"/> and <paramref name="beforeMessageId"/> form a newest-first keyset cursor.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<ChatMessageSnapshot> Messages)> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid senderMemberId = default,
        long fromUnixMs = 0,
        long toUnixMs = 0,
        int limit = 50,
        long beforeUnixMs = 0,
        Guid beforeMessageId = default,
        CancellationToken ct = default);

    /// <summary>Replaces the text body of the caller's own message.</summary>
    Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default);

    /// <summary>Recalls a message, erasing its content and leaving a tombstone.</summary>
    Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>Sets or replaces the caller's single reaction on a message.</summary>
    Task<OpStatus> SetReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default);

    /// <summary>Removes the caller's reaction from a message.</summary>
    Task<OpStatus> RemoveReactionAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>Announces that the caller started or stopped typing in a room (ephemeral).</summary>
    Task<OpStatus> SetTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default);

    /// <summary>Loads the other members' read positions for a room.</summary>
    Task<RoomReadStatesOutcome> GetRoomReadStatesAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited typing pushes.</summary>
    IDisposable SubscribeRoomTyping(Action<RoomTypingPush> callback);

    /// <summary>Subscribes to unsolicited read-receipt pushes.</summary>
    IDisposable SubscribeRoomReadReceipts(Action<RoomReadReceiptPush> callback);
}
