// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Showcase;

public sealed partial class ShowcaseWorkspaceSession : IChannelFriendInviteWorkspaceSession
{
    private const string FriendInviteGreeting = "Mình là Bích Ngọc, mình muốn hỏi về gói dùng cho cửa hàng.";

    /// <inheritdoc />
    public event Action<Guid, Guid, ChannelFriendInviteItem>? ChannelFriendInviteChanged;

    /// <inheritdoc />
    public bool? CanAnswerChannelFriendInvites => true;

    /// <inheritdoc />
    public Task<ChannelFriendInviteReply> AnswerChannelFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct = default)
    {
        int index = _messages.TryGetValue(roomId, out List<ChatMessageItem>? list)
            ? list.FindIndex(m => m.MessageId == messageId)
            : -1;
        if (list is null || index < 0 || list[index].FriendInvite is not { IsClosed: false } held)
        {
            return Task.FromResult(new ChannelFriendInviteReply(OpStatus.Conflict, ChannelFriendRequestRefusal.None, null));
        }

        ChannelFriendInviteItem now = held with
        {
            State = answer == ChannelFriendInviteAnswer.Accept
                ? ChannelFriendInviteState.Accepted
                : answer == ChannelFriendInviteAnswer.Decline ? ChannelFriendInviteState.Declined : ChannelFriendInviteState.NoLongerOpen,
            ClosedAtUtc = DateTimeOffset.UtcNow,
        };
        list[index] = list[index] with { FriendInvite = now };
        this.ChannelFriendInviteChanged?.Invoke(roomId, messageId, now);
        if (answer == ChannelFriendInviteAnswer.Accept && _rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            _rooms[roomId] = room with { IsCustomerStranger = false };
            this.OmnichannelConversationChanged?.Invoke(_rooms[roomId]);
        }

        return Task.FromResult(new ChannelFriendInviteReply(OpStatus.Ok, ChannelFriendRequestRefusal.None, now));
    }

    // One person whose request waits, so that the line and the card can be seen and answered.
    private void SeedShowcaseFriendInvite(DateTimeOffset now)
    {
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-000000002003");
        Guid contactId = Guid.Parse("01930000-0000-7000-8000-000000009003");
        DateTimeOffset asked = now.AddMinutes(-40);
        _rooms[roomId] = new ConversationRoomItem
        {
            RoomId = roomId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            ChannelAccountId = ShowcaseSeedCatalog.ShowcaseChannelAccountId,
            ChannelContactId = contactId,
            Title = "Bích Ngọc",
            ContactName = "Bích Ngọc",
            Topic = "Zalo cá nhân",
            AvatarColorIndex = 4,
            IsCustomerStranger = true,
            LastSeq = 1,
            UnreadCount = 1,
            LastMessagePreview = FriendInviteGreeting,
            LastActivityAtUtc = asked,
        };
        _members[roomId] = [];
        _messages[roomId] =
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
                Body = FriendInviteGreeting,
                CreatedAtUtc = asked,
                FriendInvite = new ChannelFriendInviteItem(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, asked),
            },
        ];
    }
}
