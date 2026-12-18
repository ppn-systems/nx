// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Services;

/// <summary>
/// Rich offline showcase <see cref="IWorkspaceSession"/> demonstrating Internal Chat (DM, public/private channels,
/// inline quote-replies, reactions, audited Oversee mode) and Omnichannel Inbox (Zalo personal + Facebook Messenger).
/// </summary>
public sealed class ShowcaseWorkspaceSession : IWorkspaceSession
{
    private readonly TimeProvider _time;
    private readonly Dictionary<Guid, ConversationRoomItem> _rooms = [];
    private readonly Dictionary<Guid, List<ChatMessageItem>> _messages = [];
    private readonly Dictionary<Guid, List<ConversationMemberItem>> _members = [];
    private readonly List<QuickReplyTemplate> _quickReplies = [];
    private readonly List<(Guid RoomId, bool IsTyping)> _typingHistory = [];
    private readonly List<(Guid RoomId, long UpToRoomSeq)> _markedReadHistory = [];

    private readonly Guid _meId = Guid.Parse("01930000-0000-7000-8000-000000000100");
    private readonly Guid _minhAnhId = Guid.Parse("01930000-0000-7000-8000-000000000101");
    private readonly Guid _quocBaoId = Guid.Parse("01930000-0000-7000-8000-000000000102");
    private readonly Guid _thaoVyId = Guid.Parse("01930000-0000-7000-8000-000000000103");
    private readonly Guid _hoangNamId = Guid.Parse("01930000-0000-7000-8000-000000000104");

    /// <summary>Initializes a new <see cref="ShowcaseWorkspaceSession"/>.</summary>
    public ShowcaseWorkspaceSession(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        DateTimeOffset now = _time.GetUtcNow();

        Guid orgId = Guid.Parse("01930000-0000-7000-8000-000000000001");
        PinnedServerEndpoint server = new()
        {
            HostKey = "chat.ppnsystems.vn:443",
            WebSocketUrl = "wss://chat.ppnsystems.vn/ws/",
            ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
        };

        this.Account = new ServerAccountDescriptor
        {
            ScopeKey = ServerScopeKey.Compute(server.HostKey, orgId, _meId),
            Server = server,
            OrganizationId = orgId,
            OrganizationName = "PPN Systems",
            OrganizationSlug = "ppn-systems",
            MemberId = _meId,
            DisplayName = "Nguyễn Văn Đạt",
            Email = "dat.nguyen@ppnsystems.vn",
            IsShowcase = true,
        };

        this.SeedShowcaseData(now);
    }

    /// <inheritdoc />
    public ServerAccountDescriptor Account { get; }

    /// <summary>Recorded typing indicator calls for verification in tests.</summary>
    public IReadOnlyList<(Guid RoomId, bool IsTyping)> TypingHistory => _typingHistory;

    /// <summary>Recorded read-receipt calls for verification in tests.</summary>
    public IReadOnlyList<(Guid RoomId, long UpToRoomSeq)> MarkReadHistory => _markedReadHistory;

    /// <inheritdoc />
    public event Action<ChatMessageItem>? MessageReceived;

    /// <inheritdoc />
    public event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <summary>Simulates a new incoming message from another participant on the active session.</summary>
    public ChatMessageItem SimulateIncomingMessage(Guid roomId, string senderName, string body, bool mentionsMe = false)
    {
        ArgumentNullException.ThrowIfNull(senderName);
        ArgumentNullException.ThrowIfNull(body);

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            throw new InvalidOperationException("Room not found in showcase session.");
        }

        long nextSeq = room.LastSeq + 1;
        DateTimeOffset now = _time.GetUtcNow();
        ChatMessageItem msg = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = nextSeq,
            SenderId = _minhAnhId,
            SenderName = senderName,
            SenderColorIndex = 1,
            IsMine = false,
            MentionsMe = mentionsMe,
            Body = body,
            CreatedAtUtc = now,
        };

        _messages[roomId].Add(msg);
        _rooms[roomId] = room with
        {
            LastSeq = nextSeq,
            UnreadCount = room.UnreadCount + 1,
            MentionCount = mentionsMe ? room.MentionCount + 1 : room.MentionCount,
            LastMessageSenderPrefix = senderName + ": ",
            LastMessagePreview = body,
            LastActivityAtUtc = now,
        };

        this.MessageReceived?.Invoke(msg);
        return msg;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        _ = ct;
        List<ConversationRoomItem> list = [.. _rooms.Values];
        list.Sort(static (a, b) =>
        {
            int pinCmp = b.IsPinned.CompareTo(a.IsPinned);
            return pinCmp != 0 ? pinCmp : b.LastActivityAtUtc.CompareTo(a.LastActivityAtUtc);
        });
        return Task.FromResult<IReadOnlyList<ConversationRoomItem>>(list);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default)
    {
        _ = ct;
        if (_messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. list]);
        }

        return Task.FromResult<IReadOnlyList<ChatMessageItem>>([]);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        _ = ct;
        if (_members.TryGetValue(roomId, out List<ConversationMemberItem>? list))
        {
            return Task.FromResult<IReadOnlyList<ConversationMemberItem>>([.. list]);
        }

        return Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<QuickReplyTemplate>> LoadQuickRepliesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<QuickReplyTemplate>>([.. _quickReplies]);
    }

    /// <inheritdoc />
    public Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        CancellationToken ct = default)
    {
        _ = mentionIds;
        _ = ct;

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            throw new InvalidOperationException("Room not found in showcase session.");
        }

        long nextSeq = room.LastSeq + 1;
        DateTimeOffset now = _time.GetUtcNow();
        ChatMessageItem msg = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = nextSeq,
            ClientMessageId = clientMessageId,
            SenderId = _meId,
            SenderName = this.Account.DisplayName,
            SenderColorIndex = 0,
            IsMine = true,
            IsInternalNote = isInternalNote,
            Body = body,
            QuoteReply = quoteReply,
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = now,
        };

        _messages[roomId].Add(msg);
        _rooms[roomId] = room with
        {
            LastSeq = nextSeq,
            LastReadSeq = nextSeq,
            LastMessageSenderPrefix = isInternalNote ? "Ghi chú: " : "Bạn: ",
            LastMessagePreview = body,
            LastActivityAtUtc = now,
        };

        return Task.FromResult(msg);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReactionSummaryItem>> ToggleReactionAsync(
        Guid roomId,
        Guid messageId,
        string emoji,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return Task.FromResult<IReadOnlyList<ReactionSummaryItem>>([]);
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].MessageId != messageId)
            {
                continue;
            }

            List<ReactionSummaryItem> updated = [.. list[i].Reactions];
            int idx = updated.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
            if (idx >= 0)
            {
                ReactionSummaryItem existing = updated[idx];
                if (existing.ReactedByMe)
                {
                    if (existing.Count <= 1)
                    {
                        updated.RemoveAt(idx);
                    }
                    else
                    {
                        updated[idx] = existing with { Count = existing.Count - 1, ReactedByMe = false };
                    }
                }
                else
                {
                    updated[idx] = existing with { Count = existing.Count + 1, ReactedByMe = true };
                }
            }
            else
            {
                updated.Add(new ReactionSummaryItem(emoji, 1, true));
            }

            list[i] = list[i] with { Reactions = updated };
            return Task.FromResult<IReadOnlyList<ReactionSummaryItem>>(updated);
        }

        return Task.FromResult<IReadOnlyList<ReactionSummaryItem>>([]);
    }

    /// <inheritdoc />
    public Task MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        _ = ct;
        _markedReadHistory.Add((roomId, upToRoomSeq));
        if (_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            long newLastRead = Math.Max(room.LastReadSeq, Math.Min(upToRoomSeq, room.LastSeq));
            _rooms[roomId] = room with
            {
                LastReadSeq = newLastRead,
                UnreadCount = 0,
                MentionCount = 0,
            };
            this.RoomReadStateUpdated?.Invoke(roomId, newLastRead, 0);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
    {
        _ = ct;
        _typingHistory.Add((roomId, isTyping));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ConversationRoomItem> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate,
        CancellationToken ct = default)
    {
        _ = ct;
        Guid roomId = Guid.CreateVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        ConversationRoomItem room = new()
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = isPrivate ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
            Title = name,
            Topic = topic,
            AvatarColorIndex = Math.Abs(roomId.GetHashCode()) % 6,
            MemberCount = 1,
            LastSeq = 1,
            LastReadSeq = 1,
            LastMessagePreview = "Đã tạo kênh mới",
            LastActivityAtUtc = now,
        };

        _rooms[roomId] = room;
        _messages[roomId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = roomId,
                RoomSeq = 1,
                SenderId = _meId,
                SenderName = this.Account.DisplayName,
                IsSystem = true,
                Body = isPrivate ? "Kênh riêng tư đã được khởi tạo." : "Kênh công khai đã được khởi tạo.",
                CreatedAtUtc = now,
            },
        ];
        _members[roomId] =
        [
            new ConversationMemberItem
            {
                MemberId = _meId,
                DisplayName = this.Account.DisplayName,
                RoleLabel = "Chủ phòng",
                IsOnline = true,
                AvatarColorIndex = 0,
            },
        ];

        return Task.FromResult(room);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void SeedShowcaseData(DateTimeOffset now)
        => ShowcaseSeedCatalog.Populate(
            now,
            _meId,
            _minhAnhId,
            _quocBaoId,
            _thaoVyId,
            _hoangNamId,
            _rooms,
            _messages,
            _members,
            _quickReplies);
}
