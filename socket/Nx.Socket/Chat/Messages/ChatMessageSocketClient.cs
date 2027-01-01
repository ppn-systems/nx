// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Socket.Chat.Messages;

/// <summary>Room messages: send, sync, history, search, edit, recall, reactions, pins, typing and read receipts.</summary>
internal sealed class ChatMessageSocketClient : IChatMessageSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ChatMessageSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Sends a message (or inline quote-reply) idempotently to a room.</summary>
    public async Task<SendMessageOutcome> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        Guid? replyToMessageId = null,
        Guid[]? mentionIds = null,
        bool mentionAll = false,
        Guid? attachmentObjectId = null,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<SendMessage> lease = PacketFactory<SendMessage>.Acquire();
        SendMessage packet = lease.Value;
        packet.RoomId = roomId;
        packet.ClientMessageId = clientMessageId;
        packet.ReplyToMessageId = replyToMessageId ?? Guid.Empty;
        packet.Body = body ?? string.Empty;
        packet.MentionIds = mentionIds ?? [];
        packet.MentionAll = mentionAll;
        packet.AttachmentObjectId = attachmentObjectId ?? Guid.Empty;

        using SendMessageReply reply = await _channel
            .RequestIdempotentAsync<SendMessageReply>(packet, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return new SendMessageOutcome(
            reply.Status,
            reply.MessageId,
            reply.RoomSeq,
            reply.CreatedAtUnixMs);
    }

    /// <summary>Advances the member's monotonic read cursor in a room.</summary>
    public Task<OpStatus> MarkRoomReadAsync(
        Guid roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<MarkRoomRead, MutationResult, OpStatus>(
            p =>
            {
                p.RoomId = roomId;
                p.UpToRoomSeq = upToRoomSeq;
            },
            static reply => reply.Status,
            ct,
            RequestRetryMode.Idempotent);

    /// <summary>Synchronizes state-based timeline deltas (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    public async Task<SyncRoomOutcome> SyncRoomAsync(
        Guid roomId,
        long sinceModSeq,
        int limit = 200,
        long lowestHeldSeq = 0,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<SyncRoom> lease = PacketFactory<SyncRoom>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.SinceModSeq = sinceModSeq;
        lease.Value.Limit = limit;
        lease.Value.LowestHeldSeq = lowestHeldSeq;

        using SyncRoomReply reply = await _channel
            .RequestIdempotentAsync<SyncRoomReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return new SyncRoomOutcome(
            reply.Status,
            reply.HasMore,
            ChatMessageMapper.CopyMessages(reply.Messages))
        {
            ClearedUpToSeq = reply.ClearedUpToSeq,
            HiddenMessageIds = [.. reply.HiddenMessageIds],
        };
    }

    /// <summary>Fetches older messages in a room strictly before <paramref name="beforeRoomSeq"/>.</summary>
    public Task<RoomHistoryOutcome> GetRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default)
        => this.ReadHistoryAsync(roomId, beforeRoomSeq, Guid.Empty, limit, ct);

    /// <summary>Fetches the page of a room that holds <paramref name="messageId"/>.</summary>
    public Task<RoomHistoryOutcome> GetRoomHistoryAroundAsync(
        Guid roomId,
        Guid messageId,
        int limit = 50,
        CancellationToken ct = default)
        => this.ReadHistoryAsync(roomId, 0, messageId, limit, ct);

    private async Task<RoomHistoryOutcome> ReadHistoryAsync(Guid roomId, long beforeRoomSeq, Guid aroundMessageId, int limit, CancellationToken ct)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<GetRoomHistory> lease = PacketFactory<GetRoomHistory>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.BeforeRoomSeq = beforeRoomSeq;
        lease.Value.Limit = limit;
        lease.Value.AroundMessageId = aroundMessageId;

        using GetRoomHistoryReply reply = await _channel
            .RequestIdempotentAsync<GetRoomHistoryReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return new RoomHistoryOutcome(
            reply.Status,
            reply.HasMore,
            ChatMessageMapper.CopyMessages(reply.Messages))
        {
            BeforeRoomSeq = reply.BeforeRoomSeq,
        };
    }

    /// <summary>
    /// Subscribes to unsolicited room timeline pushes, copying pooled wire payloads into immutable
    /// <see cref="ChatTimelinePush"/> snapshots inside the callback.
    /// </summary>
    public IDisposable SubscribeRoomTimeline(Action<ChatTimelinePush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return _channel.Subscribe<RoomTimelineEvent>(pkt =>
        {
            ChatMessageSnapshot message = ChatMessageMapper.CopyMessage(pkt.Message);
            callback(new ChatTimelinePush(message, pkt.QuotedSenderMemberId));
        });
    }

    /// <summary>Hides one message for the caller only.</summary>
    public Task<OpStatus> HideMessageForMeAsync(
        Guid roomId,
        Guid messageId,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<HideMessageForMe>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageId = messageId;
            },
            ct);

    /// <summary>Pins or unpins a message in a room.</summary>
    public Task<OpStatus> SetMessagePinnedAsync(
        Guid roomId,
        Guid messageId,
        bool isPinned,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<SetMessagePinned>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageId = messageId;
                packet.IsPinned = isPinned;
            },
            ct);

    /// <summary>Searches messages inside a room.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<ChatMessageSnapshot> Messages)> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid senderMemberId = default,
        long fromUnixMs = 0,
        long toUnixMs = 0,
        int limit = 50,
        long beforeUnixMs = 0,
        Guid beforeMessageId = default,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<SearchRoomMessages> lease = PacketFactory<SearchRoomMessages>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.Query = query ?? string.Empty;
        lease.Value.SenderMemberId = senderMemberId;
        lease.Value.FromUnixMs = fromUnixMs;
        lease.Value.ToUnixMs = toUnixMs;
        lease.Value.Limit = limit;
        lease.Value.BeforeUnixMs = beforeUnixMs;
        lease.Value.BeforeMessageId = beforeMessageId;

        using SearchRoomMessagesReply reply = await _channel
            .RequestAsync<SearchRoomMessagesReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, ChatMessageMapper.CopyMessages(reply.Messages));
    }

    /// <inheritdoc />
    public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return _channel.SendMutationAsync<EditMessage>(packet => PopulateEditMessage(packet, roomId, messageId, body), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _channel.SendMutationAsync<RecallMessage>(packet => PopulateRecallMessage(packet, roomId, messageId), ct);

    internal static void PopulateEditMessage(EditMessage packet, Guid roomId, Guid messageId, string body)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
        packet.Body = body;
    }

    internal static void PopulateRecallMessage(RecallMessage packet, Guid roomId, Guid messageId)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
    }

    /// <inheritdoc />
    public Task<OpStatus> SetReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(emoji);
        return _channel.SendMutationAsync<SetReaction>(packet => PopulateSetReaction(packet, roomId, messageId, emoji), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> RemoveReactionAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _channel.SendMutationAsync<RemoveReaction>(packet => PopulateRemoveReaction(packet, roomId, messageId), ct);

    internal static void PopulateSetReaction(SetReaction packet, Guid roomId, Guid messageId, string emoji)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
        packet.Emoji = emoji;
    }

    internal static void PopulateRemoveReaction(RemoveReaction packet, Guid roomId, Guid messageId)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
    }

    /// <summary>Announces that the caller started or stopped typing in a room (ephemeral, never persisted).</summary>
    public Task<OpStatus> SetTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetTyping>(
            p => PopulateSetTyping(p, roomId, isTyping),
            ct);

    /// <summary>Loads the other members' read positions for a room (identities only in small rooms).</summary>
    public Task<RoomReadStatesOutcome> GetRoomReadStatesAsync(Guid roomId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetRoomReadStates, GetRoomReadStatesReply, RoomReadStatesOutcome>(
            req => req.RoomId = roomId,
            static reply => ToReadStatesOutcome(reply),
            ct,
            RequestRetryMode.Idempotent);

    /// <summary>Subscribes to unsolicited typing pushes, copying the pooled payload inside the callback.</summary>
    public IDisposable SubscribeRoomTyping(Action<RoomTypingPush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return _channel.Subscribe<RoomTypingEvent>(pkt => callback(ToTypingPush(pkt)));
    }

    /// <summary>Subscribes to unsolicited read-receipt pushes, copying the pooled payload inside the callback.</summary>
    public IDisposable SubscribeRoomReadReceipts(Action<RoomReadReceiptPush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return _channel.Subscribe<RoomReadReceiptEvent>(pkt => callback(ToReadReceiptPush(pkt)));
    }

    internal static void PopulateSetTyping(SetTyping request, Guid roomId, bool isTyping)
    {
        request.RoomId = roomId;
        request.IsTyping = isTyping;
    }

    /// <summary>Copies the pooled reply arrays so the outcome outlives the packet.</summary>
    internal static RoomReadStatesOutcome ToReadStatesOutcome(GetRoomReadStatesReply reply)
        => new(reply.Status, reply.ReceiptsEnabled, reply.IsAggregate, [.. reply.MemberIds], [.. reply.ReadSeqs]);

    internal static RoomTypingPush ToTypingPush(RoomTypingEvent packet)
        => new(packet.RoomId, packet.MemberId, packet.IsTyping);

    internal static RoomReadReceiptPush ToReadReceiptPush(RoomReadReceiptEvent packet)
        => new(packet.RoomId, packet.MemberId, packet.LastReadSeq);
}
