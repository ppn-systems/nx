// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Rooms;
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
        this.OrganizationProfileChanged?.Invoke();
    }

    /// <inheritdoc />
    public Task<PublicChannelPage> ListPublicChannelsAsync(string query, Guid afterRoomId, CancellationToken ct = default)
    {
        _ = ct;
        string wanted = VietnameseTextFolder.Fold((query ?? string.Empty).Trim());
        IEnumerable<PublicChannelItem> joined = _rooms.Values
            .Where(static r => r.Section == WorkspaceSection.InternalChat && r.Kind == ConversationKind.PublicChannel && !r.IsOverseeReadOnly)
            .Select(static r => new PublicChannelItem(r.RoomId, r.Title, r.Topic, r.MemberCount, true));
        List<PublicChannelItem> found =
        [
            .. joined.Concat(_openChannels)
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
        int index = _openChannels.FindIndex(c => c.RoomId == roomId);
        if (index < 0)
        {
            return Task.FromResult(_rooms.ContainsKey(roomId) ? OpStatus.Ok : OpStatus.NotFound);
        }

        PublicChannelItem channel = _openChannels[index];
        _openChannels.RemoveAt(index);
        _rooms[roomId] = new ConversationRoomItem
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = channel.Name,
            Topic = channel.Topic,
            MemberCount = channel.MemberCount + 1,
            MyRole = RoomMemberRole.Member,
            LastActivityAtUtc = _time.GetUtcNow(),
        };
        _messages[roomId] = [];
        _members[roomId] =
        [
            new ConversationMemberItem
            {
                MemberId = _meId,
                DisplayName = this.Account.DisplayName,
                Role = RoomMemberRole.Member,
                RoleLabel = "Thành viên",
                AvatarColorIndex = 0,
            },
        ];
        return Task.FromResult(OpStatus.Ok);
    }
}
