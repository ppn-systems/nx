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
    {
        List<ConversationMemberItem> teamMembers =
        [
            new ConversationMemberItem { MemberId = _meId, DisplayName = "Nguyễn Văn Đạt", RoleLabel = "Chủ phòng", IsOnline = true, AvatarColorIndex = 0 },
            new ConversationMemberItem { MemberId = _minhAnhId, DisplayName = "Nguyễn Minh Anh", RoleLabel = "Điều phối", IsOnline = true, AvatarColorIndex = 1 },
            new ConversationMemberItem { MemberId = _quocBaoId, DisplayName = "Trần Quốc Bảo", RoleLabel = "Thành viên", IsOnline = true, AvatarColorIndex = 2 },
            new ConversationMemberItem { MemberId = _thaoVyId, DisplayName = "Lê Thảo Vy", RoleLabel = "Thành viên", IsOnline = false, AvatarColorIndex = 3 },
            new ConversationMemberItem { MemberId = _hoangNamId, DisplayName = "Phạm Hoàng Nam", RoleLabel = "Thành viên", IsOnline = true, AvatarColorIndex = 4 },
        ];

        _quickReplies.AddRange(
        [
            new QuickReplyTemplate("/chaomung", "Lời chào chuẩn", "Dạ em chào anh/chị ạ! Em là Đạt từ bộ phận hỗ trợ PPN Systems, em xin phép kiểm tra thông tin cho mình ngay nhé."),
            new QuickReplyTemplate("/baogia", "Gửi bảng giá v2", "Em gửi anh/chị bảng giá gói Doanh nghiệp & Tự vận hành mới nhất. Anh/chị cần tư vấn gói nào để em hỗ trợ chi tiết ạ?"),
            new QuickReplyTemplate("/kythuat", "Chuyển bộ phận chuyên môn", "Dạ em đã ghi nhận yêu cầu và chuyển bộ phận chuyên môn hỗ trợ ngay. Bên em sẽ phản hồi anh/chị trong khoảng 15 phút ạ."),
            new QuickReplyTemplate("/camon", "Kết thúc hỗ trợ", "Dạ cảm ơn anh/chị đã tin tưởng sử dụng dịch vụ. Nếu cần hỗ trợ thêm anh/chị cứ nhắn tin cho bên em nhé!"),
        ]);

        // 1. Primary Coordination Channel (with quote-reply, reactions, unread divider)
        Guid backendId = Guid.Parse("01930000-0000-7000-8000-000000001001");
        Guid backendMsg2Id = Guid.Parse("01930000-0000-7000-8000-000000002002");
        _rooms[backendId] = new ConversationRoomItem
        {
            RoomId = backendId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "điều-phối-dự-án",
            Topic = "Kế hoạch triển khai & Phối hợp liên phòng ban",
            AvatarColorIndex = 1,
            IsPinned = true,
            LastSeq = 5,
            LastReadSeq = 3,
            UnreadCount = 2,
            MentionCount = 1,
            MemberCount = 24,
            LastMessageSenderPrefix = "Minh Anh: ",
            LastMessagePreview = "@Nguyễn Văn Đạt bảng tổng hợp chi phí và tiến độ tháng này đã sẵn sàng rồi nhé!",
            LastActivityAtUtc = now.AddMinutes(-2),
            PinnedMessageId = backendMsg2Id,
            PinnedMessagePreview = "Chốt lịch họp tổng kết tiến độ dự án lúc 17:00 hôm nay.",
        };
        _members[backendId] = teamMembers;
        _messages[backendId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002001"),
                RoomId = backendId,
                RoomSeq = 1,
                SenderId = _quocBaoId,
                SenderName = "Trần Quốc Bảo",
                SenderColorIndex = 2,
                Body = "Mọi người rà soát giúp mình danh sách hạng mục bàn giao đợt 2 trước buổi chiều nhé.",
                CreatedAtUtc = now.AddHours(-3),
                Reactions = [new ReactionSummaryItem("👍", 3, false)],
            },
            new ChatMessageItem
            {
                MessageId = backendMsg2Id,
                RoomId = backendId,
                RoomSeq = 2,
                SenderId = _meId,
                SenderName = "Nguyễn Văn Đạt",
                SenderColorIndex = 0,
                IsMine = true,
                Body = "Chốt lịch họp tổng kết tiến độ dự án lúc 17:00 hôm nay. Các nhóm gửi báo cáo tóm tắt trước 16:00 giúp mình nha!",
                DeliveryState = MessageDeliveryState.Seen,
                CreatedAtUtc = now.AddHours(-2).AddMinutes(10),
                Reactions = [new ReactionSummaryItem("🚀", 4, true), new ReactionSummaryItem("❤️", 2, false)],
            },
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002003"),
                RoomId = backendId,
                RoomSeq = 3,
                SenderId = _thaoVyId,
                SenderName = "Lê Thảo Vy",
                SenderColorIndex = 3,
                Body = "Nhóm mình đã hoàn thiện xong bộ tài liệu hướng dẫn cho khách hàng mới rồi nhé.",
                Attachment = new ChatAttachmentPreview
                {
                    FileName = "Tai_Lieu_Huong_Dan_Khach_Hang.png",
                    FileSizeLabel = "1.4 MB",
                    PreviewTitle = "Bản minh họa quy trình bàn giao khách hàng mới",
                    PreviewSummary = "Ảnh tổng hợp 4 bước tiếp nhận và hỗ trợ khách hàng doanh nghiệp",
                    IsImage = true,
                },
                CreatedAtUtc = now.AddMinutes(-18),
            },
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002004"),
                RoomId = backendId,
                RoomSeq = 4,
                SenderId = _minhAnhId,
                SenderName = "Nguyễn Minh Anh",
                SenderColorIndex = 1,
                Body = "Bên điều phối đã xác nhận đầy đủ lịch hẹn với các bộ phận liên quan.",
                QuoteReply = new QuoteReplyPreview(backendMsg2Id, "Nguyễn Văn Đạt", "Chốt lịch họp tổng kết tiến độ dự án lúc 17:00 hôm nay."),
                CreatedAtUtc = now.AddMinutes(-3),
                Reactions = [new ReactionSummaryItem("🔥", 2, false)],
            },
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002005"),
                RoomId = backendId,
                RoomSeq = 5,
                SenderId = _minhAnhId,
                SenderName = "Nguyễn Minh Anh",
                SenderColorIndex = 1,
                MentionsMe = true,
                Body = "@Nguyễn Văn Đạt bảng tổng hợp chi phí và tiến độ tháng này đã sẵn sàng rồi nhé!",
                CreatedAtUtc = now.AddMinutes(-2),
            },
        ];

        // 2. Direct Message with Nguyễn Minh Anh
        Guid dmMinhAnhId = Guid.Parse("01930000-0000-7000-8000-000000001002");
        _rooms[dmMinhAnhId] = new ConversationRoomItem
        {
            RoomId = dmMinhAnhId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            Title = "Nguyễn Minh Anh",
            Topic = "Đang hoạt động",
            AvatarColorIndex = 1,
            IsOnline = true,
            LastSeq = 2,
            LastReadSeq = 2,
            MemberCount = 2,
            LastMessageSenderPrefix = "Bạn: ",
            LastMessagePreview = "Vâng chị, em đã chuẩn bị đầy đủ hồ sơ và bảng kế hoạch chi tiết rồi ạ!",
            LastActivityAtUtc = now.AddMinutes(-9),
        };
        _members[dmMinhAnhId] = [teamMembers[0], teamMembers[1]];
        _messages[dmMinhAnhId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = dmMinhAnhId,
                RoomSeq = 1,
                SenderId = _minhAnhId,
                SenderName = "Nguyễn Minh Anh",
                SenderColorIndex = 1,
                Body = "Đạt ơi chiều nay 15:00 mình trao đổi nhanh về lịch bàn giao cho bên Minh Tâm nhé.",
                CreatedAtUtc = now.AddMinutes(-12),
            },
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = dmMinhAnhId,
                RoomSeq = 2,
                SenderId = _meId,
                SenderName = "Nguyễn Văn Đạt",
                SenderColorIndex = 0,
                IsMine = true,
                DeliveryState = MessageDeliveryState.Seen,
                Body = "Vâng chị, em đã chuẩn bị đầy đủ hồ sơ và bảng kế hoạch chi tiết rồi ạ!",
                CreatedAtUtc = now.AddMinutes(-9),
                Reactions = [new ReactionSummaryItem("❤️", 1, false)],
            },
        ];

        // 3. Public announcements
        Guid announceId = Guid.Parse("01930000-0000-7000-8000-000000001003");
        _rooms[announceId] = new ConversationRoomItem
        {
            RoomId = announceId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "thông-báo-chung",
            Topic = "Thông báo toàn công ty",
            AvatarColorIndex = 4,
            IsMuted = true,
            LastSeq = 1,
            LastReadSeq = 1,
            MemberCount = 128,
            LastMessageSenderPrefix = "Phạm Hoàng Nam: ",
            LastMessagePreview = "Lịch nghỉ lễ và cập nhật chính sách bảo mật dữ liệu cá nhân.",
            LastActivityAtUtc = now.AddHours(-5),
        };
        _members[announceId] = teamMembers;
        _messages[announceId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = announceId,
                RoomSeq = 1,
                SenderId = _hoangNamId,
                SenderName = "Phạm Hoàng Nam",
                SenderColorIndex = 4,
                Body = "Lịch nghỉ lễ và cập nhật chính sách bảo mật dữ liệu cá nhân đã được đăng trong tài liệu nội bộ.",
                CreatedAtUtc = now.AddHours(-5),
            },
        ];

        // 4. Private design & communications channel
        Guid designId = Guid.Parse("01930000-0000-7000-8000-000000001004");
        _rooms[designId] = new ConversationRoomItem
        {
            RoomId = designId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "truyền-thông-sự-kiện",
            Topic = "Ấn phẩm truyền thông & Sự kiện khách hàng",
            AvatarColorIndex = 3,
            LastSeq = 1,
            LastReadSeq = 0,
            UnreadCount = 1,
            MemberCount = 6,
            LastMessageSenderPrefix = "Thảo Vy: ",
            LastMessagePreview = "Đã cập nhật bộ tài liệu giới thiệu dịch vụ quý mới, mọi người xem góp ý giúp mình nhé.",
            LastActivityAtUtc = now.AddMinutes(-35),
        };
        _members[designId] = [teamMembers[0], teamMembers[3]];
        _messages[designId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = designId,
                RoomSeq = 1,
                SenderId = _thaoVyId,
                SenderName = "Lê Thảo Vy",
                SenderColorIndex = 3,
                Body = "Đã cập nhật bộ tài liệu giới thiệu dịch vụ quý mới, mọi người xem góp ý giúp mình nhé.",
                Attachment = new ChatAttachmentPreview
                {
                    FileName = "An_Pham_Su_Kien_Quy_Moi.png",
                    FileSizeLabel = "2.1 MB",
                    PreviewTitle = "Thiết kế banner sự kiện tri ân khách hàng",
                    PreviewSummary = "Bản xem trước bố cục ngang chuẩn hiển thị màn hình lớn",
                    IsImage = true,
                },
                CreatedAtUtc = now.AddMinutes(-35),
            },
        ];

        // 5. Read-Only Review Room
        Guid overseeId = Guid.Parse("01930000-0000-7000-8000-000000001005");
        _rooms[overseeId] = new ConversationRoomItem
        {
            RoomId = overseeId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "tài-chính-nội-bộ",
            Topic = "Đối soát chứng từ & Thanh toán",
            AvatarColorIndex = 5,
            IsOverseeReadOnly = true,
            LastSeq = 1,
            LastReadSeq = 1,
            MemberCount = 5,
            LastMessageSenderPrefix = "Quốc Bảo: ",
            LastMessagePreview = "Đối soát hóa đơn quý IV hoàn tất.",
            LastActivityAtUtc = now.AddDays(-1),
        };
        _members[overseeId] = [teamMembers[2], teamMembers[4]];
        _messages[overseeId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = overseeId,
                RoomSeq = 1,
                SenderId = _quocBaoId,
                SenderName = "Trần Quốc Bảo",
                SenderColorIndex = 2,
                Body = "Đối soát hóa đơn quý IV đã hoàn tất và lưu trữ đầy đủ hồ sơ chứng từ.",
                CreatedAtUtc = now.AddDays(-1),
            },
        ];

        // 6. Omnichannel #1 — Zalo Personal (with merged identity + Amber Internal Note)
        Guid omniZaloId = Guid.Parse("01930000-0000-7000-8000-000000002001");
        Guid custZaloId = Guid.Parse("01930000-0000-7000-8000-000000009001");
        _rooms[omniZaloId] = new ConversationRoomItem
        {
            RoomId = omniZaloId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ExternalChannelKind.ZaloPersonal,
            Title = "Chị Lan Anh (Công ty Minh Tâm)",
            Topic = "Zalo cá nhân · Đã hợp nhất hồ sơ Messenger",
            AvatarColorIndex = 0,
            IsOnline = true,
            IsPinned = true,
            LastSeq = 3,
            LastReadSeq = 2,
            UnreadCount = 1,
            LastMessageSenderPrefix = "Lan Anh: ",
            LastMessagePreview = "Bên mình muốn triển khai cho 120 nhân viên thì chi phí thế nào em?",
            LastActivityAtUtc = now.AddMinutes(-1),
            AssigneeName = "Nguyễn Văn Đạt",
            CustomerHandle = "Zalo: 0909 882 xxx",
            LinkedChannelsSummary = "Zalo Cá nhân + Facebook Messenger",
            Tags = ["VIP", "Báo giá", "Doanh nghiệp"],
        };
        _members[omniZaloId] = [teamMembers[0], teamMembers[1]];
        _messages[omniZaloId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = omniZaloId,
                RoomSeq = 1,
                SenderId = custZaloId,
                SenderName = "Chị Lan Anh",
                SenderColorIndex = 2,
                Body = "Chào bạn, công ty mình đang tìm giải pháp chat nội bộ kết hợp CSKH Zalo & Facebook.",
                CreatedAtUtc = now.AddMinutes(-14),
            },
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = omniZaloId,
                RoomSeq = 2,
                SenderId = _minhAnhId,
                SenderName = "Nguyễn Minh Anh",
                SenderColorIndex = 1,
                IsInternalNote = true,
                Body = "Ghi chú nội bộ: Khách hàng doanh nghiệp do đối tác giới thiệu, ưu tiên tư vấn gói 150 nhân sự kèm hỗ trợ triển khai tận nơi.",
                CreatedAtUtc = now.AddMinutes(-8),
            },
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = omniZaloId,
                RoomSeq = 3,
                SenderId = custZaloId,
                SenderName = "Chị Lan Anh",
                SenderColorIndex = 2,
                Body = "Bên mình muốn triển khai cho 120 nhân viên thì chi phí thế nào em?",
                CreatedAtUtc = now.AddMinutes(-1),
            },
        ];

        // 7. Omnichannel #2 — Facebook Page Messenger (with 24h window indicator)
        Guid omniFbId = Guid.Parse("01930000-0000-7000-8000-000000002002");
        Guid custFbId = Guid.Parse("01930000-0000-7000-8000-000000009002");
        _rooms[omniFbId] = new ConversationRoomItem
        {
            RoomId = omniFbId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ExternalChannelKind.FacebookMessenger,
            Title = "Anh Tuấn Kiệt",
            Topic = "Facebook Messenger · Trang chính thức",
            AvatarColorIndex = 3,
            IsOnline = true,
            LastSeq = 2,
            LastReadSeq = 2,
            LastMessageSenderPrefix = "Bạn: ",
            LastMessagePreview = "Dạ có ạ! Nhân sự bên mình có thể đăng nhập và trao đổi công việc đồng bộ trên cả máy tính lẫn điện thoại rất thuận tiện ạ.",
            LastActivityAtUtc = now.AddMinutes(-24),
            AssigneeName = "Nguyễn Văn Đạt",
            CustomerHandle = "FB Page: PPN Systems",
            LinkedChannelsSummary = "Facebook Messenger",
            MessengerWindowStatus = "Còn 23 giờ phản hồi tiêu chuẩn",
            Tags = ["Tư vấn dịch vụ"],
        };
        _members[omniFbId] = [teamMembers[0]];
        _messages[omniFbId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = omniFbId,
                RoomSeq = 1,
                SenderId = custFbId,
                SenderName = "Anh Tuấn Kiệt",
                SenderColorIndex = 3,
                Body = "Cho mình hỏi dịch vụ bên bạn có hỗ trợ nhân viên làm việc trên cả máy tính và điện thoại luôn không shop?",
                CreatedAtUtc = now.AddMinutes(-27),
            },
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = omniFbId,
                RoomSeq = 2,
                SenderId = _meId,
                SenderName = "Nguyễn Văn Đạt",
                SenderColorIndex = 0,
                IsMine = true,
                DeliveryState = MessageDeliveryState.Seen,
                Body = "Dạ có ạ! Nhân sự bên mình có thể đăng nhập và trao đổi công việc đồng bộ trên cả máy tính lẫn điện thoại rất thuận tiện ạ.",
                CreatedAtUtc = now.AddMinutes(-24),
            },
        ];
    }
}
