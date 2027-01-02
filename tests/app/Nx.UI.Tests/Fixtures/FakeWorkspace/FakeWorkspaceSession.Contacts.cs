// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeContacts? _contactsCalls;
    private readonly Dictionary<Guid, FriendContactItem> _friends = [];
    private readonly List<FriendRequestItem> _incomingRequests = [];
    private readonly List<FriendRequestItem> _outgoingRequests = [];
    private readonly List<RoomInvitationItem> _roomInvitations = [];
    private readonly HashSet<Guid> _blockedStrangerPeers = [];
    private readonly Dictionary<Guid, string> _colleagueEmails = [];
    private bool _allowStrangerMessages = true;

    private readonly Guid _anhTuanId = Guid.Parse("01930000-0000-7000-8000-000000000105");
    private readonly Guid _buiTruongId = Guid.Parse("01930000-0000-7000-8000-000000000106");
    private readonly Guid _vuongBaoId = Guid.Parse("01930000-0000-7000-8000-000000000107");
    private readonly Guid _thaoHienId = Guid.Parse("01930000-0000-7000-8000-000000000108");
    private readonly Guid _doThiToiId = Guid.Parse("01930000-0000-7000-8000-000000000109");
    private readonly Guid _thanhHungId = Guid.Parse("01930000-0000-7000-8000-000000000110");

    /// <summary>Gets whether the signed-in user of the fake allows 1-1 messages from non-friend colleagues.</summary>
    public bool AllowStrangerMessages => _allowStrangerMessages;

    /// <summary>Configures whether a simulated peer colleague blocks direct messages from non-friends (for testing).</summary>
    public void SetColleagueAllowStrangerMessages(Guid peerMemberId, bool allow)
    {
        if (allow)
        {
            _ = _blockedStrangerPeers.Remove(peerMemberId);
        }
        else
        {
            _ = _blockedStrangerPeers.Add(peerMemberId);
        }
    }

    /// <inheritdoc />
    public IContactWorkspaceSession Contacts => _contactsCalls ??= new FakeContacts(this);

    private sealed class FakeContacts(FakeWorkspaceSession session) : IContactWorkspaceSession
    {
        /// <inheritdoc />
        public event Action? ContactsChanged;

        /// <inheritdoc />
        public Task<ContactsSnapshot> LoadContactsAsync(CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult(new ContactsSnapshot
            {
                AllowStrangerMessages = session._allowStrangerMessages,
                Friends = [.. session._friends.Values],
                IncomingRequests = [.. session._incomingRequests],
                OutgoingRequests = [.. session._outgoingRequests],
                RoomInvitations = [.. session._roomInvitations],
            });
        }

        /// <inheritdoc />
        public Task<(OpStatus Status, Guid RequestId, bool AutoAccepted)> SendFriendRequestAsync(
            Guid targetMemberId,
            string greeting,
            string source,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> RespondFriendRequestAsync(Guid requestId, bool accept, CancellationToken ct = default)
        {
            _ = ct;
            int index = session._incomingRequests.FindIndex(r => r.RequestId == requestId);
            if (index < 0)
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            FriendRequestItem request = session._incomingRequests[index];
            session._incomingRequests.RemoveAt(index);

            if (accept)
            {
                session.PromoteToFriend(request.PeerMemberId, request.PeerDisplayName, request.PeerEmail);
            }

            this.ContactsChanged?.Invoke();
            return Task.FromResult(OpStatus.Ok);
        }

        /// <inheritdoc />
        public Task<OpStatus> CancelFriendRequestAsync(Guid requestId, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> RemoveFriendAsync(Guid peerMemberId, CancellationToken ct = default)
        {
            _ = ct;
            if (!session._friends.Remove(peerMemberId))
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            session.SyncDirectRoomStrangerFlags();
            this.ContactsChanged?.Invoke();
            return Task.FromResult(OpStatus.Ok);
        }

        /// <inheritdoc />
        public Task<OpStatus> SendRoomInvitationAsync(Guid roomId, Guid inviteeMemberId, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> RespondRoomInvitationAsync(Guid invitationId, bool accept, CancellationToken ct = default)
        {
            _ = ct;
            int index = session._roomInvitations.FindIndex(i => i.InvitationId == invitationId);
            if (index < 0)
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            RoomInvitationItem inv = session._roomInvitations[index];
            session._roomInvitations.RemoveAt(index);

            if (accept && !session._rooms.ContainsKey(inv.RoomId))
            {
                DateTimeOffset now = session._time.GetUtcNow();
                session._rooms[inv.RoomId] = new ConversationRoomItem
                {
                    RoomId = inv.RoomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PrivateChannel,
                    Title = inv.RoomName,
                    Topic = "Nhóm phối hợp công việc",
                    AvatarColorIndex = inv.AvatarColorIndex,
                    LastSeq = 1,
                    LastReadSeq = 0,
                    UnreadCount = 1,
                    MemberCount = inv.MemberCount + 1,
                    LastMessageSenderPrefix = inv.InviterDisplayName + ": ",
                    LastMessagePreview = "Chào mừng bạn đã tham gia nhóm!",
                    LastActivityAtUtc = now,
                };
                session._members[inv.RoomId] =
                [
                    new ConversationMemberItem
                    {
                        MemberId = session._meId,
                        DisplayName = session.Account.DisplayName,
                        AvatarColorIndex = 0,
                    },
                    new ConversationMemberItem
                    {
                        MemberId = inv.InviterMemberId,
                        DisplayName = inv.InviterDisplayName,
                        Role = RoomMemberRole.Owner,
                        AvatarColorIndex = AvatarPalette.FromId(inv.InviterMemberId),
                    },
                ];
                session._messages[inv.RoomId] =
                [
                    new ChatMessageItem
                    {
                        MessageId = Guid.CreateVersion7(),
                        RoomId = inv.RoomId,
                        RoomSeq = 1,
                        SenderId = inv.InviterMemberId,
                        SenderName = inv.InviterDisplayName,
                        SenderColorIndex = AvatarPalette.FromId(inv.InviterMemberId),
                        Body = "Chào mừng bạn đã tham gia nhóm!",
                        CreatedAtUtc = now,
                    },
                ];
            }

            this.ContactsChanged?.Invoke();
            return Task.FromResult(OpStatus.Ok);
        }

        /// <inheritdoc />
        public Task<OpStatus> SetStrangerMessagingPrivacyAsync(bool allowStrangerMessages, CancellationToken ct = default)
        {
            _ = ct;
            session._allowStrangerMessages = allowStrangerMessages;
            this.ContactsChanged?.Invoke();
            return Task.FromResult(OpStatus.Ok);
        }
    }

    private void SeedContacts(DateTimeOffset now)
    {
        _friends.Clear();
        _incomingRequests.Clear();
        _outgoingRequests.Clear();
        _roomInvitations.Clear();
        _colleagueEmails.Clear();

        _colleagueEmails[_minhAnhId] = "minhanh.nguyen@ppnsystems.vn";
        _colleagueEmails[_quocBaoId] = "quocbao.tran@ppnsystems.vn";
        _colleagueEmails[_thaoVyId] = "thaovy.le@ppnsystems.vn";
        _colleagueEmails[_hoangNamId] = "hoangnam.pham@ppnsystems.vn";
        _colleagueEmails[_anhTuanId] = "anhtuan.le@ppnsystems.vn";
        _colleagueEmails[_buiTruongId] = "truong.bui@ppnsystems.vn";
        _colleagueEmails[_vuongBaoId] = "vuongbao@ppnsystems.vn";
        _colleagueEmails[_thaoHienId] = "thaohien@ppnsystems.vn";
        _colleagueEmails[_doThiToiId] = "thitoi.do@ppnsystems.vn";
        _colleagueEmails[_thanhHungId] = "thanhhung@ppnsystems.vn";

        this.AddSeedFriend(_anhTuanId, "Anh Tuấn Lê");
        this.AddSeedFriend(_buiTruongId, "Bùi Trường");
        this.AddSeedFriend(_thaoVyId, "Lê Thảo Vy");
        this.AddSeedFriend(_minhAnhId, "Nguyễn Minh Anh");
        this.AddSeedFriend(_hoangNamId, "Phạm Hoàng Nam");
        this.AddSeedFriend(_quocBaoId, "Trần Quốc Bảo");

        _incomingRequests.Add(new FriendRequestItem
        {
            RequestId = Guid.Parse("01930000-0000-7000-8000-000000007001"),
            PeerMemberId = _vuongBaoId,
            PeerDisplayName = "Vương Bảo",
            PeerEmail = _colleagueEmails[_vuongBaoId],
            Greeting = "Xin chào anh Đạt, mình bên bộ phận Kinh doanh. Kết bạn để tiện phối hợp dự án nhé!",
            Source = "directory",
            AvatarColorIndex = AvatarPalette.FromId(_vuongBaoId),
            CreatedAtUtc = now.AddHours(-5),
        });
        _incomingRequests.Add(new FriendRequestItem
        {
            RequestId = Guid.Parse("01930000-0000-7000-8000-000000007002"),
            PeerMemberId = _doThiToiId,
            PeerDisplayName = "Đỗ Thị Tới",
            PeerEmail = _colleagueEmails[_doThiToiId],
            Greeting = "Chào anh Đạt, em bên bộ phận Vận hành, anh đồng ý kết bạn giúp em nha!",
            Source = "chat",
            AvatarColorIndex = AvatarPalette.FromId(_doThiToiId),
            CreatedAtUtc = now.AddDays(-1),
        });

        _outgoingRequests.Add(new FriendRequestItem
        {
            RequestId = Guid.Parse("01930000-0000-7000-8000-000000007003"),
            PeerMemberId = _thanhHungId,
            PeerDisplayName = "Thanh Hùng",
            PeerEmail = _colleagueEmails[_thanhHungId],
            Greeting = "Xin chào, mình là Nguyễn Văn Đạt. Kết bạn với mình nhé!",
            Source = "directory",
            AvatarColorIndex = AvatarPalette.FromId(_thanhHungId),
            CreatedAtUtc = now.AddDays(-2),
        });

        _roomInvitations.Add(new RoomInvitationItem
        {
            InvitationId = Guid.Parse("01930000-0000-7000-8000-000000008001"),
            RoomId = Guid.Parse("01930000-0000-7000-8000-000000001099"),
            RoomName = "Kế hoạch Quý mới",
            MemberCount = 8,
            InviterMemberId = _minhAnhId,
            InviterDisplayName = "Nguyễn Minh Anh",
            AvatarColorIndex = 2,
            CreatedAtUtc = now.AddHours(-3),
        });
    }

    private void AddSeedFriend(Guid memberId, string displayName)
        => _friends[memberId] = new FriendContactItem
        {
            MemberId = memberId,
            DisplayName = displayName,
            Email = _colleagueEmails.GetValueOrDefault(memberId, string.Empty),
            AvatarColorIndex = AvatarPalette.FromId(memberId),
        };

    private void PromoteToFriend(Guid memberId, string displayName, string email)
    {
        _friends[memberId] = new FriendContactItem
        {
            MemberId = memberId,
            DisplayName = displayName,
            Email = email,
            AvatarColorIndex = AvatarPalette.FromId(memberId),
        };

        this.SyncDirectRoomStrangerFlags();
    }

    private void SyncDirectRoomStrangerFlags()
    {
        Guid[] keys = [.. _rooms.Keys];
        for (int i = 0; i < keys.Length; i++)
        {
            Guid key = keys[i];
            ConversationRoomItem room = _rooms[key];
            if (room.Section == WorkspaceSection.InternalChat
                && room.Kind == ConversationKind.Direct
                && room.PeerMemberId != Guid.Empty)
            {
                bool isStranger = !_friends.ContainsKey(room.PeerMemberId);
                if (room.IsStranger != isStranger)
                {
                    _rooms[key] = room with { IsStranger = isStranger };
                }
            }
        }
    }

    private IReadOnlyList<ConversationMemberItem> BuildDirectory()
        =>
        [
            .. FakeWorkspaceData.CreateColleagues(_minhAnhId, _quocBaoId, _thaoVyId, _hoangNamId),
            new ConversationMemberItem { MemberId = _anhTuanId, DisplayName = "Anh Tuấn Lê", AvatarColorIndex = AvatarPalette.FromId(_anhTuanId) },
            new ConversationMemberItem { MemberId = _buiTruongId, DisplayName = "Bùi Trường", AvatarColorIndex = AvatarPalette.FromId(_buiTruongId) },
            new ConversationMemberItem { MemberId = _vuongBaoId, DisplayName = "Vương Bảo", AvatarColorIndex = AvatarPalette.FromId(_vuongBaoId) },
            new ConversationMemberItem { MemberId = _thaoHienId, DisplayName = "Thảo Hiền", AvatarColorIndex = AvatarPalette.FromId(_thaoHienId) },
            new ConversationMemberItem { MemberId = _doThiToiId, DisplayName = "Đỗ Thị Tới", AvatarColorIndex = AvatarPalette.FromId(_doThiToiId) },
            new ConversationMemberItem { MemberId = _thanhHungId, DisplayName = "Thanh Hùng", AvatarColorIndex = AvatarPalette.FromId(_thanhHungId) },
        ];
}
