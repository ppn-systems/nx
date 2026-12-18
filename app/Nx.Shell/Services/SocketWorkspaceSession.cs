// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

/// <summary>
/// Live <see cref="IWorkspaceSession"/> wrapping a key-pinned <see cref="ISocketSession"/> over Nalix WebSocket.
/// </summary>
public sealed class SocketWorkspaceSession : IWorkspaceSession
{
    private readonly ISocketSession _socket;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IDisposable _timelineSub;
    private readonly IDisposable _listSub;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SocketWorkspaceSession"/>.</summary>
    public SocketWorkspaceSession(
        ServerAccountDescriptor account,
        ISocketSession socket,
        LocalizationService? localization = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(socket);

        this.Account = account;
        _socket = socket;
        _loc = localization ?? new LocalizationService();
        _time = time ?? TimeProvider.System;

        _timelineSub = _socket.SubscribeRoomTimeline(this.OnTimelinePush);
        _listSub = _socket.SubscribeRoomListChanges(this.OnListPush);
    }

    /// <inheritdoc />
    public ServerAccountDescriptor Account { get; }

    /// <inheritdoc />
    public event Action<ChatMessageItem>? MessageReceived;

    /// <inheritdoc />
    public event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        SyncRoomsOutcome outcome = await _socket.SyncRoomsAsync(ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return [];
        }

        List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
        for (int i = 0; i < outcome.Rooms.Count; i++)
        {
            ChatRoomSummarySnapshot s = outcome.Rooms[i];
            ConversationKind kind = s.Kind switch
            {
                RoomKind.Direct => ConversationKind.Direct,
                RoomKind.PublicChannel => ConversationKind.PublicChannel,
                RoomKind.PrivateChannel => ConversationKind.PrivateChannel,
                _ => ConversationKind.Direct,
            };

            string title = s.Kind == RoomKind.Direct && string.IsNullOrWhiteSpace(s.Name)
                ? _loc.Format("FallbackMemberNameFormat", s.PeerMemberId.ToString("N")[..6])
                : s.Name;

            rooms.Add(new ConversationRoomItem
            {
                RoomId = s.RoomId,
                Section = WorkspaceSection.InternalChat,
                Kind = kind,
                ExternalChannel = ExternalChannelKind.None,
                Title = title,
                Topic = s.Topic,
                AvatarColorIndex = Math.Abs(s.RoomId.GetHashCode()) % 6,
                LastSeq = s.LastSeq,
                LastReadSeq = s.LastReadSeq,
                UnreadCount = s.UnreadCountCapped,
                MentionCount = s.MentionCount + s.AllMentionCountCapped,
                MemberCount = s.MemberCount,
                LastActivityAtUtc = _time.GetUtcNow(),
            });
        }

        return rooms;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default)
    {
        SyncRoomOutcome outcome = await _socket.SyncRoomAsync(roomId, sinceModSeq: 0, limit: 200, ct: ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return [];
        }

        List<ChatMessageItem> items = new(outcome.Messages.Count);
        for (int i = 0; i < outcome.Messages.Count; i++)
        {
            items.Add(this.MapMessage(outcome.Messages[i]));
        }

        return items;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        _ = roomId;
        _ = ct;
        return Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<QuickReplyTemplate>> LoadQuickRepliesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<QuickReplyTemplate>>([]);
    }

    /// <inheritdoc />
    public async Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        CancellationToken ct = default)
    {
        if (isInternalNote)
        {
            throw new NotSupportedException("Omnichannel internal notes are not supported over the internal chat socket session.");
        }
        ArgumentNullException.ThrowIfNull(mentionIds);
        Guid[] mentions = mentionIds.Count == 0 ? [] : [.. mentionIds];

        SendMessageOutcome outcome = await _socket.SendMessageAsync(
            roomId,
            clientMessageId,
            body,
            quoteReply?.TargetMessageId,
            mentions,
            mentionAll: false,
            ct: ct).ConfigureAwait(false);

        return new ChatMessageItem
        {
            MessageId = outcome.IsOk ? outcome.MessageId : clientMessageId,
            RoomId = roomId,
            RoomSeq = outcome.RoomSeq,
            ClientMessageId = clientMessageId,
            SenderId = this.Account.MemberId,
            SenderName = this.Account.DisplayName,
            SenderColorIndex = 0,
            IsMine = true,
            Body = body,
            QuoteReply = quoteReply,
            DeliveryState = outcome.IsOk ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = outcome.CreatedAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(outcome.CreatedAtUnixMs)
                : _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReactionSummaryItem>> ToggleReactionAsync(
        Guid roomId,
        Guid messageId,
        string emoji,
        CancellationToken ct = default)
    {
        _ = roomId;
        _ = messageId;
        _ = emoji;
        _ = ct;
        return Task.FromResult<IReadOnlyList<ReactionSummaryItem>>([]);
    }

    /// <inheritdoc />
    public async Task MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
        => _ = await _socket.MarkRoomReadAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);

    /// <inheritdoc />
    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
    {
        _ = roomId;
        _ = isTyping;
        _ = ct;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<ConversationRoomItem> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate,
        CancellationToken ct = default)
    {
        RoomKind kind = isPrivate ? RoomKind.PrivateChannel : RoomKind.PublicChannel;
        OpenRoomOutcome outcome = await _socket.CreateChannelAsync(kind, name, topic, ct: ct).ConfigureAwait(false);

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = isPrivate ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
            Title = name,
            Topic = topic,
            AvatarColorIndex = Math.Abs(outcome.RoomId.GetHashCode()) % 6,
            MemberCount = 1,
            LastSeq = outcome.LastSeq,
            LastActivityAtUtc = _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timelineSub.Dispose();
        _listSub.Dispose();
        await _socket.DisposeAsync().ConfigureAwait(false);
    }

    private void OnTimelinePush(ChatTimelinePush push)
        => this.MessageReceived?.Invoke(this.MapMessage(push.Message));

    private void OnListPush(ChatRoomListPush push)
    {
        if (push.ChangeKind == RoomListChangeKind.ReadStateUpdated)
        {
            this.RoomReadStateUpdated?.Invoke(push.RoomId, push.LastReadSeq, push.MentionCount);
        }
    }

    private ChatMessageItem MapMessage(ChatMessageSnapshot s)
    {
        bool isMine = s.SenderId == this.Account.MemberId;
        bool mentionsMe = s.MentionAll;
        for (int i = 0; i < s.MentionIds.Count; i++)
        {
            if (s.MentionIds[i] == this.Account.MemberId)
            {
                mentionsMe = true;
                break;
            }
        }

        return new ChatMessageItem
        {
            MessageId = s.MessageId,
            RoomId = s.RoomId,
            RoomSeq = s.RoomSeq,
            ClientMessageId = s.ClientMessageId,
            SenderId = s.SenderId,
            SenderName = isMine
                ? this.Account.DisplayName
                : _loc.Format("FallbackColleagueNameFormat", s.SenderId.ToString("N")[..4]),
            SenderColorIndex = Math.Abs(s.SenderId.GetHashCode()) % 6,
            IsMine = isMine,
            IsSystem = s.Kind == MessageKind.System,
            Body = s.IsRecalled ? string.Empty : s.Body,
            QuoteReply = s.ReplyToMessageId == Guid.Empty
                ? null
                : new QuoteReplyPreview(
                    s.ReplyToMessageId,
                    _loc.Get("QuoteOriginalAuthorFallback"),
                    _loc.Get("QuoteOriginalSnippetFallback")),
            MentionsMe = mentionsMe,
            IsEdited = s.EditedAtUnixMs > 0,
            IsRecalled = s.IsRecalled,
            DeliveryState = MessageDeliveryState.Seen,
            CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(s.CreatedAtUnixMs),
        };
    }
}
