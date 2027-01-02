// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    // Public groups the signed-in user can find but has not joined.
    private readonly List<PublicChannelItem> _openChannels =
    [
        new(Guid.Parse("01930000-0000-7000-8000-000000007001"), "Câu lạc bộ đọc sách", "Mỗi tháng một cuốn sách", 12, false),
        new(Guid.Parse("01930000-0000-7000-8000-000000007002"), "Đào tạo nội bộ", "Lịch học và tài liệu đào tạo", 34, false),
        new(Guid.Parse("01930000-0000-7000-8000-000000007003"), "Thể thao cuối tuần", string.Empty, 8, false),
    ];

    /// <summary>Gives or takes the right to find and join public groups, as a sign-in that arrives later would.</summary>
    public void SetCanJoinPublicChannels(bool canJoin)
    {
        HashSet<string> nodes = [.. this.Account.EffectivePermissions];
        _ = canJoin ? nodes.Add("chat.channel.join_public") : nodes.Remove("chat.channel.join_public");
        this.Account = this.Account with { EffectivePermissions = nodes };
        this.ProfileOfOrganization.RaiseChanged();
    }

    private FakeRoomDirectory? _roomDirectoryCalls;

    /// <inheritdoc />
    public IRoomDirectoryWorkspaceSession RoomDirectory => _roomDirectoryCalls ??= new FakeRoomDirectory(this);

    private sealed class FakeRoomDirectory(FakeWorkspaceSession session) : IRoomDirectoryWorkspaceSession
    {
        /// <inheritdoc />
        public Task<ConversationRoomItem?> CreateChannelAsync(
            string name,
            string topic,
            bool isPrivate = true,
            IReadOnlyList<Guid>? initialMemberIds = null,
            CancellationToken ct = default)
        {
            _ = ct;
            Guid roomId = Guid.CreateVersion7();
            DateTimeOffset now = session._time.GetUtcNow();

            List<ConversationMemberItem> groupMembers =
            [
                new ConversationMemberItem
                {
                    MemberId = session._meId,
                    DisplayName = session.Account.DisplayName,
                    Role = RoomMemberRole.Owner,
                    AvatarColorIndex = 0,
                },
            ];

            if (initialMemberIds is { Count: > 0 })
            {
                for (int i = 0; i < initialMemberIds.Count; i++)
                {
                    Guid targetId = initialMemberIds[i];
                    if (targetId == session._meId || groupMembers.Exists(m => m.MemberId == targetId))
                    {
                        continue;
                    }

                    ConversationMemberItem? directoryEntry = session.FindDirectoryMember(targetId);
                    if (directoryEntry is not null)
                    {
                        groupMembers.Add(directoryEntry with { Role = RoomMemberRole.Member });
                    }
                }
            }

            ConversationRoomItem room = new()
            {
                RoomId = roomId,
                Section = WorkspaceSection.InternalChat,
                Kind = isPrivate ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
                Title = name,
                Topic = topic,
                AvatarColorIndex = AvatarPalette.FromId(roomId),
                MemberCount = groupMembers.Count,
                MyRole = RoomMemberRole.Owner,
                LastSeq = 1,
                LastReadSeq = 1,
                LastMessagePreview = "Nhóm đã được khởi tạo.",
                LastActivityAtUtc = now,
            };

            session._rooms[roomId] = room;
            session._messages[roomId] =
            [
                new ChatMessageItem
                {
                    MessageId = Guid.CreateVersion7(),
                    RoomId = roomId,
                    RoomSeq = 1,
                    SenderId = session._meId,
                    SenderName = session.Account.DisplayName,
                    IsSystem = true,
                    Body = "Nhóm đã được khởi tạo.",
                    CreatedAtUtc = now,
                },
            ];
            session._members[roomId] = groupMembers;

            return Task.FromResult<ConversationRoomItem?>(room);
        }

        /// <inheritdoc />
        public Task<PublicChannelPage> ListPublicChannelsAsync(string query, Guid afterRoomId, CancellationToken ct = default)
        {
            _ = ct;
            string wanted = VietnameseTextFolder.Fold((query ?? string.Empty).Trim());
            IEnumerable<PublicChannelItem> joined = session._rooms.Values
                .Where(static r => r.Section == WorkspaceSection.InternalChat && r.Kind == ConversationKind.PublicChannel && !r.IsOverseeReadOnly)
                .Select(static r => new PublicChannelItem(r.RoomId, r.Title, r.Topic, r.MemberCount, true));
            List<PublicChannelItem> found =
            [
                .. joined.Concat(session._openChannels)
                    .Where(c => VietnameseTextFolder.Fold(c.Name).Contains(wanted, StringComparison.Ordinal))
                    .OrderBy(static c => VietnameseTextFolder.Fold(c.Name), StringComparer.Ordinal)
                    .ThenBy(static c => c.RoomId),
            ];
            if (afterRoomId != Guid.Empty)
            {
                found = [.. found.SkipWhile(c => c.RoomId != afterRoomId).Skip(1)];
            }

            return Task.FromResult(new PublicChannelPage(OpStatus.Ok, found, false));
        }

        /// <inheritdoc />
        public Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default)
        {
            _ = ct;
            int index = session._openChannels.FindIndex(c => c.RoomId == roomId);
            if (index < 0)
            {
                return Task.FromResult(session._rooms.ContainsKey(roomId) ? OpStatus.Ok : OpStatus.NotFound);
            }

            PublicChannelItem channel = session._openChannels[index];
            session._openChannels.RemoveAt(index);
            session._rooms[roomId] = new ConversationRoomItem
            {
                RoomId = roomId,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = channel.Name,
                Topic = channel.Topic,
                MemberCount = channel.MemberCount + 1,
                MyRole = RoomMemberRole.Member,
                LastActivityAtUtc = session._time.GetUtcNow(),
            };
            session._messages[roomId] = [];
            session._members[roomId] =
            [
                new ConversationMemberItem
                {
                    MemberId = session._meId,
                    DisplayName = session.Account.DisplayName,
                    Role = RoomMemberRole.Member,
                    AvatarColorIndex = 0,
                },
            ];
            return Task.FromResult(OpStatus.Ok);
        }

        /// <inheritdoc />
        public Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default)
        {
            _ = ct;
            foreach (ConversationRoomItem existing in session._rooms.Values)
            {
                if (existing.Section == WorkspaceSection.InternalChat
                    && existing.Kind == ConversationKind.Direct
                    && (existing.PeerMemberId == peerMemberId || existing.RoomId == peerMemberId))
                {
                    return Task.FromResult<ConversationRoomItem?>(existing);
                }
            }

            IReadOnlyList<ConversationMemberItem> directory = session.BuildDirectory();
            string title = "Đồng nghiệp";
            for (int i = 0; i < directory.Count; i++)
            {
                if (directory[i].MemberId == peerMemberId)
                {
                    title = directory[i].DisplayName;
                    break;
                }
            }

            ConversationRoomItem created = new()
            {
                RoomId = Guid.CreateVersion7(),
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.Direct,
                PeerMemberId = peerMemberId,
                IsStranger = !session._friends.ContainsKey(peerMemberId),
                Title = title,
                AvatarColorIndex = AvatarPalette.FromId(peerMemberId),
                LastSeq = 0,
                LastReadSeq = 0,
                MemberCount = 2,
                LastMessagePreview = string.Empty,
                LastActivityAtUtc = session._time.GetUtcNow(),
            };

            session._rooms[created.RoomId] = created;
            session._messages[created.RoomId] = [];
            session._members[created.RoomId] =
            [
                new() { MemberId = session._meId, DisplayName = session.Account.DisplayName, AvatarColorIndex = 0 },
                new() { MemberId = peerMemberId, DisplayName = title, AvatarColorIndex = created.AvatarColorIndex },
            ];

            return Task.FromResult<ConversationRoomItem?>(created);
        }
    }

    private FakeMemberDirectory? _memberDirectoryCalls;

    /// <inheritdoc />
    public IMemberDirectoryWorkspaceSession MemberDirectory => _memberDirectoryCalls ??= new FakeMemberDirectory(this);

    private sealed class FakeMemberDirectory(FakeWorkspaceSession session) : IMemberDirectoryWorkspaceSession
    {
        /// <inheritdoc />
        public Task<MemberSearchPage> SearchOrganizationMembersAsync(
            string query,
            MemberSearchCursor? after = null,
            CancellationToken ct = default)
        {
            _ = ct;
            FoldedQuery folded = FoldedQuery.Create(query);
            List<ConversationMemberItem> matches =
            [
                .. session.BuildDirectory()
                    .Where(m => m.MemberId != session.Account.MemberId && (folded.Matches(m.DisplayName) || folded.Matches(m.Email)))
                    .OrderBy(static m => VietnameseTextFolder.Fold(m.DisplayName), StringComparer.Ordinal)
                    .ThenBy(static m => m.MemberId),
            ];

            // Every match fits one page of seed data.
            _ = after;
            return Task.FromResult(new MemberSearchPage(OpStatus.Ok, matches, null));
        }

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(
            IReadOnlyList<Guid> memberIds,
            CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult<IReadOnlyDictionary<Guid, string>>(session.BuildDirectory()
                .Where(m => memberIds.Contains(m.MemberId))
                .ToDictionary(static m => m.MemberId, static m => m.DisplayName));
        }
    }
}
