// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

public sealed partial class SocketWorkspaceOmnichannelTests
{
    [Fact]
    public async Task TheFirstRequestOfAnUnknownPerson_IsRaisedOnce_WithItsCardAndTheMark()
    {
        ISocketSession socket = CreateSocket(out Action<ChannelMessageSnapshot> pushMsg, out Action<ConversationSnapshot> pushConv);
        ArrangeChatRooms(socket);

        SocketWorkspaceSession session = CreateSession(socket, MemoryStore.Open(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            List<ChatMessageItem> received = [];
            List<ConversationRoomItem> rooms = [];
            session.MessageReceived += received.Add;
            session.CustomerConversations.OmnichannelConversationChanged += rooms.Add;

            pushMsg(Msg(1, MessageDirection.Inbound) with
            {
                FriendInvite = new ChannelFriendInviteSnapshot(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, 1_700_000_000_000, 0),
            });
            pushConv(Conv(s_omni, lastSeq: 1) with { IsStranger = true });

            Assert.Equal(ChannelFriendInviteState.Waiting, Assert.Single(received).FriendInvite!.State);
            Assert.True(rooms[^1].IsCustomerStranger);

            // The server's word, also when it takes the mark away.
            pushConv(Conv(s_omni, lastSeq: 1) with { IsStranger = false });

            Assert.False(rooms[^1].IsCustomerStranger);
            _ = Assert.Single(received);
        }
    }
}
