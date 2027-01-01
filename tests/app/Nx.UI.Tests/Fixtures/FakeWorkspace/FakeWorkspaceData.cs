// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>
/// Rich Vietnamese internal-chat and omnichannel fixture catalog used by <see cref="FakeWorkspaceSession"/>.
/// </summary>
internal static class FakeWorkspaceData
{
    /// <summary>Gets a set granting every omnichannel node.</summary>
    public static OmnichannelPermissionSet AllPermissions { get; } = OmnichannelPermissionSet.Create(
        OmnichannelPermissions.Read,
        OmnichannelPermissions.Handle,
        OmnichannelPermissions.Assign,
        OmnichannelPermissions.QuickReplyManage,
        OmnichannelPermissions.FriendRequestSend,
        OmnichannelPermissions.OwnPipeline);

    /// <summary>The channel account of the seeded customer conversations.</summary>
    internal static readonly Guid SeedChannelAccountId = Guid.Parse("01930000-0000-7000-8000-000000005001");

    public static IReadOnlyList<ConversationMemberItem> CreateColleagues(
        Guid minhAnhId,
        Guid quocBaoId,
        Guid thaoVyId,
        Guid hoangNamId)
        =>
        [
            new ConversationMemberItem { MemberId = minhAnhId, DisplayName = "Nguyễn Minh Anh", RoleLabel = "Điều phối", AvatarColorIndex = 1 },
            new ConversationMemberItem { MemberId = quocBaoId, DisplayName = "Trần Quốc Bảo", RoleLabel = "Thành viên", AvatarColorIndex = 2 },
            new ConversationMemberItem { MemberId = thaoVyId, DisplayName = "Lê Thảo Vy", RoleLabel = "Thành viên", AvatarColorIndex = 3 },
            new ConversationMemberItem { MemberId = hoangNamId, DisplayName = "Phạm Hoàng Nam", RoleLabel = "Thành viên", AvatarColorIndex = 4 },
        ];

    private static ChatMessageItem Poll(Guid roomId, long seq, Guid senderId, string sender, int color, string question, DateTimeOffset at, PollItem poll)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = seq,
            SenderId = senderId,
            SenderName = sender,
            SenderColorIndex = color,
            Body = question,
            CreatedAtUtc = at,
            Poll = poll,
        };

    public static void Populate(
        DateTimeOffset now,
        Guid meId,
        Guid minhAnhId,
        Guid quocBaoId,
        Guid thaoVyId,
        Guid hoangNamId,
        Dictionary<Guid, ConversationRoomItem> rooms,
        Dictionary<Guid, List<ChatMessageItem>> messages,
        Dictionary<Guid, List<ConversationMemberItem>> members,
        List<QuickReplyTemplate> quickReplies)
    {
        List<ConversationMemberItem> teamMembers =
        [
            new ConversationMemberItem { MemberId = meId, DisplayName = "Nguyễn Văn Đạt", RoleLabel = "Chủ phòng", Role = RoomMemberRole.Owner, AvatarColorIndex = 0 },
            .. CreateColleagues(minhAnhId, quocBaoId, thaoVyId, hoangNamId),
        ];

        quickReplies.AddRange(
        [
            new QuickReplyTemplate("/chaomung", "Lời chào chuẩn", "Dạ em chào anh/chị ạ! Em là Đạt từ bộ phận hỗ trợ PPN Systems, em xin phép kiểm tra thông tin cho mình ngay nhé."),
            new QuickReplyTemplate("/baogia", "Gửi bảng giá v2", "Em gửi anh/chị bảng giá gói Doanh nghiệp & Tự vận hành mới nhất. Anh/chị cần tư vấn gói nào để em hỗ trợ chi tiết ạ?"),
            new QuickReplyTemplate("/kythuat", "Chuyển bộ phận chuyên môn", "Dạ em đã ghi nhận yêu cầu và chuyển bộ phận chuyên môn hỗ trợ ngay. Bên em sẽ phản hồi anh/chị trong khoảng 15 phút ạ."),
            new QuickReplyTemplate("/camon", "Kết thúc hỗ trợ", "Dạ cảm ơn anh/chị đã tin tưởng sử dụng dịch vụ. Nếu cần hỗ trợ thêm anh/chị cứ nhắn tin cho bên em nhé!"),
        ]);

        // 1. Primary Coordination Channel (with quote-reply, reactions, unread divider)
        Guid backendId = Guid.Parse("01930000-0000-7000-8000-000000001001");
        Guid backendMsg2Id = Guid.Parse("01930000-0000-7000-8000-000000002002");
        rooms[backendId] = new ConversationRoomItem
        {
            RoomId = backendId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Điều phối dự án",
            MyRole = RoomMemberRole.Owner,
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
        members[backendId] = teamMembers;
        messages[backendId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002001"),
                RoomId = backendId,
                RoomSeq = 1,
                SenderId = quocBaoId,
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
                SenderId = meId,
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
                SenderId = thaoVyId,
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
                    ImageBytes = FakeSampleImages.CreatePng(0),
                    ImageWidth = 760,
                    ImageHeight = 480,
                },
                CreatedAtUtc = now.AddMinutes(-18),
            },
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002004"),
                RoomId = backendId,
                RoomSeq = 4,
                SenderId = minhAnhId,
                SenderName = "Nguyễn Minh Anh",
                SenderColorIndex = 1,
                Body = "Bên điều phối đã xác nhận đầy đủ lịch hẹn với các bộ phận liên quan.",
                Attachment = ChatAttachmentPreview.Create(Guid.Empty, "Ke_Hoach_Trien_Khai_Dot_2.pdf", "application/pdf", 655_360),
                QuoteReply = new QuoteReplyPreview(backendMsg2Id, "Nguyễn Văn Đạt", "Chốt lịch họp tổng kết tiến độ dự án lúc 17:00 hôm nay."),
                CreatedAtUtc = now.AddMinutes(-3),
                Reactions = [new ReactionSummaryItem("🔥", 2, false)],
            },
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002005"),
                RoomId = backendId,
                RoomSeq = 5,
                SenderId = minhAnhId,
                SenderName = "Nguyễn Minh Anh",
                SenderColorIndex = 1,
                MentionsMe = true,
                Body = "@Nguyễn Văn Đạt bảng tổng hợp chi phí và tiến độ tháng này đã sẵn sàng rồi nhé! https://tai-lieu.ppnsystems.vn/tien-do-thang",
                CreatedAtUtc = now.AddMinutes(-2),
            },
        ];

        // 2. Direct Message with Nguyễn Minh Anh (accepted friend)
        Guid dmMinhAnhId = Guid.Parse("01930000-0000-7000-8000-000000001002");
        rooms[dmMinhAnhId] = new ConversationRoomItem
        {
            RoomId = dmMinhAnhId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            PeerMemberId = minhAnhId,
            IsStranger = false,
            Title = "Nguyễn Minh Anh",
            AvatarColorIndex = 1,
            LastSeq = 2,
            LastReadSeq = 2,
            MemberCount = 2,
            LastMessageSenderPrefix = "Bạn: ",
            LastMessagePreview = "Vâng chị, em đã chuẩn bị đầy đủ hồ sơ và bảng kế hoạch chi tiết rồi ạ!",
            LastActivityAtUtc = now.AddMinutes(-9),
        };
        members[dmMinhAnhId] = [teamMembers[0], teamMembers[1]];
        messages[dmMinhAnhId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = dmMinhAnhId,
                RoomSeq = 1,
                SenderId = minhAnhId,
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
                SenderId = meId,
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
        rooms[announceId] = new ConversationRoomItem
        {
            RoomId = announceId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Thông báo chung",
            Topic = "Thông báo toàn công ty",
            AvatarColorIndex = 4,
            IsMuted = true,
            LastSeq = 3,
            LastReadSeq = 3,
            MemberCount = 128,
            LastMessageSenderPrefix = "Phạm Hoàng Nam: ",
            LastMessagePreview = "Liên hoan cuối năm vào lúc nào?",
            LastActivityAtUtc = now.AddHours(-5),
        };
        members[announceId] = teamMembers;
        messages[announceId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = announceId,
                RoomSeq = 1,
                SenderId = hoangNamId,
                SenderName = "Phạm Hoàng Nam",
                SenderColorIndex = 4,
                Body = "Lịch nghỉ lễ và cập nhật chính sách bảo mật dữ liệu cá nhân đã được đăng trong tài liệu nội bộ.",
                CreatedAtUtc = now.AddHours(-5),
            },
            Poll(announceId, 2, hoangNamId, "Phạm Hoàng Nam", 4, "Trưa nay ăn gì?", now.AddHours(-5), new PollItem
            {
                Options = ["Phở bò", "Cơm tấm"],
                Counts = [4, 2],
                VoterCount = 6,
                ViewerMask = 1,
                ClosedAtUtc = now.AddHours(-4),
                Version = 1,
            }),
            Poll(announceId, 3, hoangNamId, "Phạm Hoàng Nam", 4, "Liên hoan cuối năm vào lúc nào?", now.AddHours(-5), new PollItem
            {
                Options = ["Thứ Sáu, 18:00", "Thứ Bảy, 11:30", "Chủ nhật"],
                Counts = [3, 5, 1],
                VoterCount = 9,
                ViewerMask = 0,
                Version = 1,
            }),
        ];

        // 4. Private design & communications channel
        Guid designId = Guid.Parse("01930000-0000-7000-8000-000000001004");
        rooms[designId] = new ConversationRoomItem
        {
            RoomId = designId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Truyền thông & Sự kiện",
            Topic = "Ấn phẩm truyền thông & Sự kiện khách hàng",
            AvatarColorIndex = 3,
            LastSeq = 3,
            LastReadSeq = 2,
            UnreadCount = 1,
            MemberCount = 6,
            LastMessageSenderPrefix = "Thảo Vy: ",
            LastMessagePreview = "Đã cập nhật bộ tài liệu giới thiệu dịch vụ quý mới, mọi người xem góp ý giúp mình nhé.",
            LastActivityAtUtc = now.AddMinutes(-35),
        };
        members[designId] = [teamMembers[0], teamMembers[3]];
        messages[designId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = designId,
                RoomSeq = 1,
                SenderId = thaoVyId,
                SenderName = "Lê Thảo Vy",
                SenderColorIndex = 3,
                Body = "Mẫu backdrop sân khấu hội nghị khách hàng đợt 1.",
                Attachment = new ChatAttachmentPreview
                {
                    FileName = "Mau_Backdrop_Hoi_Nghi.png",
                    FileSizeLabel = "1.8 MB",
                    PreviewTitle = "Phối cảnh backdrop hội nghị khách hàng",
                    PreviewSummary = "Tỷ lệ 16:9 chuẩn trình chiếu hội trường",
                    IsImage = true,
                    ImageBytes = FakeSampleImages.CreatePng(1),
                    ImageWidth = 760,
                    ImageHeight = 480,
                },
                CreatedAtUtc = now.AddDays(-6),
            },
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = designId,
                RoomSeq = 2,
                SenderId = meId,
                SenderName = "Nguyễn Văn Đạt",
                SenderColorIndex = 0,
                IsMine = true,
                DeliveryState = MessageDeliveryState.Seen,
                Body = "Mình gửi thêm bộ nhận diện standee và thẻ đeo sự kiện hôm qua nhé.",
                Attachment = new ChatAttachmentPreview
                {
                    FileName = "Bo_Nhan_Dien_Su_Kien.png",
                    FileSizeLabel = "1.5 MB",
                    PreviewTitle = "Bộ nhận diện standee & thẻ đeo sự kiện",
                    PreviewSummary = "Bản duyệt màu in ấn chính thức",
                    IsImage = true,
                    ImageBytes = FakeSampleImages.CreatePng(2),
                    ImageWidth = 760,
                    ImageHeight = 480,
                },
                CreatedAtUtc = now.AddDays(-1),
            },
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = designId,
                RoomSeq = 3,
                SenderId = thaoVyId,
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
                    ImageBytes = FakeSampleImages.CreatePng(3),
                    ImageWidth = 760,
                    ImageHeight = 480,
                },
                CreatedAtUtc = now.AddMinutes(-35),
            },
        ];

        // 5. Read-Only Review Room
        Guid overseeId = Guid.Parse("01930000-0000-7000-8000-000000001005");
        rooms[overseeId] = new ConversationRoomItem
        {
            RoomId = overseeId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Tài chính nội bộ",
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
        members[overseeId] = [teamMembers[2], teamMembers[4]];
        messages[overseeId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = overseeId,
                RoomSeq = 1,
                SenderId = quocBaoId,
                SenderName = "Trần Quốc Bảo",
                SenderColorIndex = 2,
                Body = "Đối soát hóa đơn quý IV đã hoàn tất và lưu trữ đầy đủ hồ sơ chứng từ.",
                CreatedAtUtc = now.AddDays(-1),
            },
        ];

        // 5b. Stranger 1-1 Direct Messages (intra-organization colleagues not yet in friends list)
        Guid dmVuongBaoId = Guid.Parse("01930000-0000-7000-8000-000000001006");
        Guid vuongBaoId = Guid.Parse("01930000-0000-7000-8000-000000000107");
        rooms[dmVuongBaoId] = new ConversationRoomItem
        {
            RoomId = dmVuongBaoId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            PeerMemberId = vuongBaoId,
            IsStranger = true,
            Title = "Vương Bảo",
            AvatarColorIndex = AvatarPalette.FromId(vuongBaoId),
            LastSeq = 1,
            LastReadSeq = 0,
            UnreadCount = 1,
            MemberCount = 2,
            LastMessageSenderPrefix = "Vương Bảo: ",
            LastMessagePreview = "Chào anh Đạt, mình gửi anh thông tin lịch hẹn trao đổi kế hoạch hợp tác tuần tới ạ.",
            LastActivityAtUtc = now.AddHours(-2),
        };
        members[dmVuongBaoId] =
        [
            teamMembers[0],
            new ConversationMemberItem { MemberId = vuongBaoId, DisplayName = "Vương Bảo", RoleLabel = "Thành viên", AvatarColorIndex = AvatarPalette.FromId(vuongBaoId) },
        ];
        messages[dmVuongBaoId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = dmVuongBaoId,
                RoomSeq = 1,
                SenderId = vuongBaoId,
                SenderName = "Vương Bảo",
                SenderColorIndex = AvatarPalette.FromId(vuongBaoId),
                Body = "Chào anh Đạt, mình gửi anh thông tin lịch hẹn trao đổi kế hoạch hợp tác tuần tới ạ.",
                CreatedAtUtc = now.AddHours(-2),
            },
        ];

        Guid dmThaoHienId = Guid.Parse("01930000-0000-7000-8000-000000001007");
        Guid thaoHienId = Guid.Parse("01930000-0000-7000-8000-000000000108");
        rooms[dmThaoHienId] = new ConversationRoomItem
        {
            RoomId = dmThaoHienId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            PeerMemberId = thaoHienId,
            IsStranger = true,
            Title = "Thảo Hiền",
            AvatarColorIndex = AvatarPalette.FromId(thaoHienId),
            LastSeq = 1,
            LastReadSeq = 1,
            UnreadCount = 0,
            MemberCount = 2,
            LastMessageSenderPrefix = "Thảo Hiền: ",
            LastMessagePreview = "Em gửi anh Đạt file tổng hợp lịch đào tạo nhân sự mới trong tháng này nhé.",
            LastActivityAtUtc = now.AddDays(-2),
        };
        members[dmThaoHienId] =
        [
            teamMembers[0],
            new ConversationMemberItem { MemberId = thaoHienId, DisplayName = "Thảo Hiền", RoleLabel = "Thành viên", AvatarColorIndex = AvatarPalette.FromId(thaoHienId) },
        ];
        messages[dmThaoHienId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = dmThaoHienId,
                RoomSeq = 1,
                SenderId = thaoHienId,
                SenderName = "Thảo Hiền",
                SenderColorIndex = AvatarPalette.FromId(thaoHienId),
                Body = "Em gửi anh Đạt file tổng hợp lịch đào tạo nhân sự mới trong tháng này nhé.",
                CreatedAtUtc = now.AddDays(-2),
            },
        ];

        // 6. Omnichannel #1 — Zalo Personal (with merged identity + Amber Internal Note)
        Guid omniZaloId = Guid.Parse("01930000-0000-7000-8000-000000002001");
        Guid custZaloId = Guid.Parse("01930000-0000-7000-8000-000000009001");
        rooms[omniZaloId] = new ConversationRoomItem
        {
            RoomId = omniZaloId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Chị Lan Anh (Công ty Minh Tâm)",
            ContactName = "Chị Lan Anh (Công ty Minh Tâm)",
            ChannelAccountId = SeedChannelAccountId,
            Topic = "Zalo cá nhân · Đã hợp nhất hồ sơ Messenger",
            AvatarColorIndex = 0,
            IsPinned = true,
            LastSeq = 3,
            LastReadSeq = 2,
            UnreadCount = 1,
            LastMessageSenderPrefix = "Lan Anh: ",
            LastMessagePreview = "Bên mình muốn triển khai cho 120 nhân viên thì chi phí thế nào em?",
            LastActivityAtUtc = now.AddMinutes(-1),
            AssigneeMemberIds = [meId, minhAnhId],
            AssigneeName = "Nguyễn Văn Đạt, Nguyễn Minh Anh",
            ChannelContactId = custZaloId,
            // The two seeded customers share a number, so that the offer to merge them shows.
            CustomerHandle = "0900000123",
        };
        members[omniZaloId] = [teamMembers[0], teamMembers[1]];
        messages[omniZaloId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = omniZaloId,
                RoomSeq = 1,
                SenderId = custZaloId,
                IsFromCustomer = true,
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
                SenderId = minhAnhId,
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
                IsFromCustomer = true,
                SenderName = "Chị Lan Anh",
                SenderColorIndex = 2,
                Body = "Bên mình muốn triển khai cho 120 nhân viên thì chi phí thế nào em?",
                CreatedAtUtc = now.AddMinutes(-1),
            },
        ];

        // 7. Omnichannel #2 — Facebook Page Messenger (with 24h window indicator)
        Guid omniFbId = Guid.Parse("01930000-0000-7000-8000-000000002002");
        Guid custFbId = Guid.Parse("01930000-0000-7000-8000-000000009002");
        rooms[omniFbId] = new ConversationRoomItem
        {
            RoomId = omniFbId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.FacebookPage,
            Title = "Anh Tuấn Kiệt",
            ContactName = "Anh Tuấn Kiệt",
            ChannelAccountId = SeedChannelAccountId,
            Topic = "Facebook Messenger · Trang chính thức",
            AvatarColorIndex = 3,
            LastSeq = 2,
            LastReadSeq = 2,
            LastMessageSenderPrefix = "Bạn: ",
            LastMessagePreview = "Dạ có ạ! Nhân sự bên mình có thể đăng nhập và trao đổi công việc đồng bộ trên cả máy tính lẫn điện thoại rất thuận tiện ạ.",
            LastActivityAtUtc = now.AddMinutes(-24),
            AssigneeMemberIds = [minhAnhId],
            AssigneeName = "Nguyễn Minh Anh",
            ChannelContactId = custFbId,
            CustomerHandle = "0900000123",
            ReplyDeadlineUtc = now.AddHours(23),
        };
        members[omniFbId] = [teamMembers[0]];
        messages[omniFbId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = omniFbId,
                RoomSeq = 1,
                SenderId = custFbId,
                IsFromCustomer = true,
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
                SenderId = meId,
                SenderName = "Nguyễn Văn Đạt",
                SenderColorIndex = 0,
                IsMine = true,
                DeliveryState = MessageDeliveryState.Seen,
                Body = "Dạ có ạ! Nhân sự bên mình có thể đăng nhập và trao đổi công việc đồng bộ trên cả máy tính lẫn điện thoại rất thuận tiện ạ.",
                CreatedAtUtc = now.AddMinutes(-24),
            },
        ];

        SeedLongRoom(now, meId, minhAnhId, rooms, messages, members, teamMembers);
    }

    // More than one page, so that older messages can be read.
    private static void SeedLongRoom(
        DateTimeOffset now,
        Guid meId,
        Guid minhAnhId,
        Dictionary<Guid, ConversationRoomItem> rooms,
        Dictionary<Guid, List<ChatMessageItem>> messages,
        Dictionary<Guid, List<ConversationMemberItem>> members,
        List<ConversationMemberItem> teamMembers)
    {
        const int Count = 450;
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-000000001008");
        DateTimeOffset newest = now.AddDays(-30);
        List<ChatMessageItem> list = new(Count);
        for (int seq = 1; seq <= Count; seq++)
        {
            bool mine = seq % 3 == 0;
            list.Add(new ChatMessageItem
            {
                MessageId = Guid.Parse($"01930000-0000-7000-8000-{0x100000 + seq:x12}"),
                RoomId = roomId,
                RoomSeq = seq,
                SenderId = mine ? meId : minhAnhId,
                SenderName = mine ? "Nguyễn Văn Đạt" : "Nguyễn Minh Anh",
                IsMine = mine,
                Body = $"Nhật ký ca trực số {seq}",
                DeliveryState = MessageDeliveryState.Sent,
                CreatedAtUtc = newest.AddMinutes(-7 * (Count - seq)),
            });
        }

        rooms[roomId] = new ConversationRoomItem
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Nhật ký ca trực",
            Topic = "Ghi chép bàn giao",
            AvatarColorIndex = 5,
            MemberCount = teamMembers.Count,
            LastSeq = Count,
            LastReadSeq = Count,
            LastMessagePreview = list[^1].Body,
            LastActivityAtUtc = newest,
        };
        messages[roomId] = list;
        members[roomId] = [.. teamMembers];
    }

    // One person whose request waits, so that the line and the card can be seen and answered.
    internal static void SeedFriendInvite(
        DateTimeOffset now,
        Guid meId,
        Dictionary<Guid, ConversationRoomItem> rooms,
        Dictionary<Guid, List<ChatMessageItem>> messages,
        Dictionary<Guid, List<ConversationMemberItem>> members)
    {
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-000000002003");
        Guid contactId = Guid.Parse("01930000-0000-7000-8000-000000009003");
        DateTimeOffset asked = now.AddMinutes(-40);
        const string Greeting = "Mình là Bích Ngọc, mình muốn hỏi về gói dùng cho cửa hàng.";
        rooms[roomId] = new ConversationRoomItem
        {
            RoomId = roomId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            ChannelAccountId = SeedChannelAccountId,
            ChannelContactId = contactId,
            Title = "Bích Ngọc",
            ContactName = "Bích Ngọc",
            Topic = "Zalo cá nhân",
            AvatarColorIndex = 4,
            IsCustomerStranger = true,
            AssigneeMemberIds = [meId],
            AssigneeName = "Nguyễn Văn Đạt",
            LastSeq = 1,
            UnreadCount = 1,
            LastMessagePreview = Greeting,
            LastActivityAtUtc = asked,
        };
        members[roomId] = [];
        messages[roomId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.Parse("01930000-0000-7000-8000-000000002103"),
                RoomId = roomId,
                RoomSeq = 1,
                SenderId = contactId,
                IsFromCustomer = true,
                SenderName = "Bích Ngọc",
                SenderColorIndex = 4,
                Body = Greeting,
                CreatedAtUtc = asked,
                FriendInvite = new ChannelFriendInviteItem(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, asked),
            },
        ];
    }
}
