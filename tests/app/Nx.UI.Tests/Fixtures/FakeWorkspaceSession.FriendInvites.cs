// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession : IChannelFriendInviteWorkspaceSession
{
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
}
