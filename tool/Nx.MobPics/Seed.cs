using System.Reflection;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;

static class Seed
{
    public static readonly Guid Chat = Guid.Parse("01930000-0000-7000-8000-000000001101");
    public static readonly Guid Polls = Guid.Parse("01930000-0000-7000-8000-000000001102");
    static readonly Guid Me = Guid.Parse("01930000-0000-7000-8000-000000000100");
    public static readonly Guid Anh = Guid.Parse("01930000-0000-7000-8000-000000000101");
    static readonly Guid Bao = Guid.Parse("01930000-0000-7000-8000-000000000102");
    static readonly Guid Vy = Guid.Parse("01930000-0000-7000-8000-000000000103");
    static readonly Guid Dmine = Guid.Parse("01930000-0000-7000-8000-000000001002");

    static T F<T>(object o, string n) => (T)o.GetType().GetField(n, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;

    public static byte[][] Pictures = [];

    /// An account with no conversation yet.
    public static void Empty(ShowcaseWorkspaceSession s)
    {
        F<Dictionary<Guid, ConversationRoomItem>>(s, "_rooms").Clear();
    }

    public static void Fill(ShowcaseWorkspaceSession s)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Dictionary<Guid, ConversationRoomItem> rooms = F<Dictionary<Guid, ConversationRoomItem>>(s, "_rooms");
        Dictionary<Guid, List<ChatMessageItem>> msgs = F<Dictionary<Guid, List<ChatMessageItem>>>(s, "_messages");
        Dictionary<Guid, List<ConversationMemberItem>> members = F<Dictionary<Guid, List<ConversationMemberItem>>>(s, "_members");
        List<ConversationMemberItem> team = members.Values.First(static m => m.Count == 5);

        // Neutral organization, address and mail in place of the fixture's.
        typeof(ShowcaseWorkspaceSession).GetProperty("Account")!.SetValue(s, s.Account with
        {
            OrganizationName = "Trung tâm Mẫu", OrganizationSlug = "trung-tam-mau", Email = "thanh-vien@example.test",
            Server = s.Account.Server with { HostKey = "chat.example.test:443", WebSocketUrl = "wss://chat.example.test/ws/" },
        });
        foreach (List<ChatMessageItem> l in msgs.Values)
        {
            for (int i = 0; i < l.Count; i++)
            {
                l[i] = l[i] with { Body = l[i].Body.Replace("tai-lieu.ppnsystems.vn", "tai-lieu.example.test").Replace("PPN Systems", "Trung tâm Mẫu") };
            }
        }

        typeof(ShowcaseWorkspaceSession).GetMethod("EnsureManagementSeeded", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, null);
        foreach (string held in new[] { "_friends", "_profiles", "_incomingRequests", "_outgoingRequests" })
        {
            object all = F<object>(s, held);
            foreach (object? o in all is System.Collections.IDictionary d ? d.Values : (System.Collections.IEnumerable)all)
            {
                foreach (PropertyInfo p in o!.GetType().GetProperties())
                {
                    if (p.PropertyType == typeof(string) && p.CanWrite && p.GetValue(o) is string t && t.Contains("ppnsystems.vn"))
                    {
                        p.SetValue(o, t.Replace("ppnsystems.vn", "example.test"));
                    }
                }
            }
        }

        byte[][] pics = [.. msgs.Values.SelectMany(static l => l).Select(static m => m.Attachment?.ImageBytes).OfType<byte[]>()];
        Pictures = pics;
        ChatAttachmentPreview Pic(int i, string name) => new()
        {
            FileName = name, FileSizeLabel = "1.4 MB", IsImage = true, ImageBytes = pics[i % pics.Length], ImageWidth = 760, ImageHeight = 480,
            PreviewTitle = string.Empty, PreviewSummary = string.Empty,
        };

        long seq = 0;
        List<ChatMessageItem> chat = [];
        ChatMessageItem M(List<ChatMessageItem> to, Guid room, Guid who, double minutesAgo, string body, Func<ChatMessageItem, ChatMessageItem>? more = null)
        {
            ConversationMemberItem m = team.First(t => t.MemberId == who);
            ChatMessageItem item = new()
            {
                MessageId = Guid.CreateVersion7(), RoomId = room, RoomSeq = ++seq, SenderId = who, SenderName = m.DisplayName, SenderColorIndex = m.AvatarColorIndex,
                IsMine = who == Me, Body = body, DeliveryState = who == Me ? MessageDeliveryState.Seen : MessageDeliveryState.Sent, CreatedAtUtc = now.AddMinutes(-minutesAgo),
            };
            item = more?.Invoke(item) ?? item;
            to.Add(item);
            return item;
        }

        _ = M(chat, Chat, Bao, 95, "Trần Quốc Bảo đã thêm Phạm Hoàng Nam vào nhóm", static m => m with { IsSystem = true });
        _ = M(chat, Chat, Anh, 90, "Chào cả nhà, tuần sau mình tổ chức buổi giao lưu với khách hàng nhé.");
        ChatMessageItem ask = M(chat, Chat, Anh, 89, "Mọi người xem giúp mình địa điểm và số lượng khách dự kiến với ạ.", static m => m with { Reactions = [new ReactionSummaryItem("👍", 3, true), new ReactionSummaryItem("❤️", 1, false)] });
        _ = M(chat, Chat, Me, 80, "Ok chị, để em xem.");
        _ = M(chat, Chat, Me, 78, "Em đề xuất hội trường tầng 3 vì có sẵn máy chiếu, sức chứa khoảng 120 người và chỗ gửi xe rộng. Nếu khách đăng ký vượt 100 thì mình mở thêm phòng bên cạnh, chỉ cần kéo vách ngăn là dùng được ngay. Phần nước uống và bánh em đã hỏi giá hai nơi, chênh nhau không nhiều nên ưu tiên bên giao sớm.", m => m with { QuoteReply = new QuoteReplyPreview(ask.MessageId, ask.SenderName, ask.Body), Reactions = [new ReactionSummaryItem("🔥", 2, false)] });
        _ = M(chat, Chat, Vy, 60, "Đây là mẫu phông nền, mọi người góp ý giúp mình.", m => m with { Attachment = Pic(1, "Mau_Phong_Nen.png") });
        _ = M(chat, Chat, Vy, 59, string.Empty, static m => m with { Attachment = ChatAttachmentPreview.Create(Guid.Empty, "Ke_hoach_giao_luu_khach_hang_thang_1.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 348_160) });
        _ = M(chat, Chat, Me, 45, string.Empty, m => m with { Attachment = Pic(2, "Standee.png") });
        _ = M(chat, Chat, Me, 44, "Bản standee em sửa lại màu rồi ạ.", static m => m with { DeliveryState = MessageDeliveryState.Sent });
        _ = M(chat, Chat, Me, 43, string.Empty, static m => m with { Attachment = ChatAttachmentPreview.Create(Guid.Empty, "Bang_chi_phi.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", 92_160) });
        _ = M(chat, Chat, Bao, 12, "Đẹp đó 👏👏 Để mình gửi in luôn trong chiều nay nhé, in xong mình báo cả nhóm.", static m => m with { Reactions = [new ReactionSummaryItem("👍", 4, true)] });
        _ = M(chat, Chat, Anh, 5, "Cảm ơn mọi người nhiều nha!");
        ChatMessageItem last = M(chat, Chat, Me, 3, "Dạ không có gì ạ 😄");
        Room(Chat, "Tổ sự kiện khách hàng", "Giao lưu tháng 1", 2, chat, "Bạn: ", last.Body, 3);

        seq = 0;
        List<ChatMessageItem> polls = [];
        static PollItem P(string[] o, int[] c, int voters, int? mask, bool multi = false, bool anon = false, DateTimeOffset? closes = null, DateTimeOffset? closed = null)
            => new() { Options = o, Counts = c, VoterCount = voters, ViewerMask = mask, Multiple = multi, Anonymous = anon, ClosesAtUtc = closes, ClosedAtUtc = closed, Version = 1 };
        _ = M(polls, Polls, Bao, 300, "Trưa nay ăn gì cả nhà?", m => m with { Poll = P(["Cơm tấm", "Bún bò", "Phở"], [5, 2, 1], 8, 1, closed: now.AddMinutes(-240)) });
        _ = M(polls, Polls, Me, 120, "Ngày nào mọi người đi được?", m => m with { Poll = P(["Thứ Sáu, sau giờ làm", "Sáng thứ Bảy", "Chiều Chủ nhật"], [3, 6, 2], 9, 3, multi: true, closes: now.AddDays(2)) });
        _ = M(polls, Polls, Anh, 60, "Chọn địa điểm liên hoan cuối năm giúp mình nhé", m => m with { Poll = P(["Nhà hàng sân vườn gần văn phòng, có chỗ cho trẻ em", "Quán lẩu nướng ở trung tâm", "Đặt tiệc tại văn phòng"], [4, 3, 0], 7, 2) });
        _ = M(polls, Polls, Vy, 10, "Màu áo đồng phục năm sau?", m => m with { Poll = P(["Xanh dương", "Trắng", "Xanh rêu", "Đen"], [0, 0, 0, 0], 0, 0, anon: true, closes: now.AddHours(20)) });
        Room(Polls, "Liên hoan cuối năm", "Bình chọn", 3, polls, "Lê Thảo Vy: ", "Màu áo đồng phục năm sau?", 10);

        void Room(Guid id, string title, string topic, int color, List<ChatMessageItem> list, string prefix, string preview, double ago)
        {
            rooms[id] = new ConversationRoomItem
            {
                RoomId = id, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PrivateChannel, Title = title, Topic = topic, AvatarColorIndex = color,
                LastSeq = list[^1].RoomSeq, LastReadSeq = list[^1].RoomSeq, MemberCount = team.Count, LastMessageSenderPrefix = prefix, LastMessagePreview = preview, LastActivityAtUtc = now.AddMinutes(-ago),
            };
            msgs[id] = list;
            members[id] = [.. team];
        }
    }
}
