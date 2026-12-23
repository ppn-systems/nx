// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Edit/recall made while this client was offline arrive through the <c>SyncRoom</c> mod-seq delta and converge the stored rows.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; real sessions are disposed via await using.")]
public sealed class SocketWorkspaceMessageActionTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d100");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000d101");

    [Fact]
    public async Task OfflineEditDeliveredBySyncRoomDelta_UpdatesStoredRowAndCursor()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Rooms.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<Nx.Socket.Omnichannel.ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanges(Arg.Any<Action<Nx.Socket.Omnichannel.ConversationSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Nx.Socket.Omnichannel.SyncConversationsOutcome(OpStatus.Forbidden, []));

        ChatMessageSnapshot[] initial = [Snap(1, 1, "a"), Snap(2, 2, "b"), Snap(3, 3, "c")];
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Ok(initial));

        // While offline: message 2 was edited (modSeq 4) and message 3 recalled (modSeq 5); each consumed a room seq.
        ChatMessageSnapshot edited = initial[1] with { ModSeq = 4, Body = "b-edited", EditedAtUnixMs = 5 };
        ChatMessageSnapshot recalled = initial[2] with { ModSeq = 5, Body = string.Empty, IsRecalled = true };
        _ = socket.Messages.SyncRoomAsync(s_room, 3, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Ok(edited, recalled));

        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        SocketWorkspaceSession session = new(
            new ServerAccountDescriptor
            {
                ScopeKey = ScopeKey,
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = s_me,
                DisplayName = "Tôi",
            },
            socket,
            localStore: store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> second = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            Assert.Equal(3, second.Count);
            Assert.Equal("b-edited", second[1].Body);
            Assert.True(second[1].IsEdited);
            Assert.True(second[2].IsRecalled);
            Assert.Equal(string.Empty, second[2].Body);
            Assert.Equal(5, await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        }
    }

    private static SyncRoomOutcome Ok(params ChatMessageSnapshot[] messages)
        => new(OpStatus.Ok, s_room, false, messages);

    private static ChatMessageSnapshot Snap(long modSeq, long roomSeq, string body)
        => new(
            Guid.Parse($"01930000-0000-7000-8000-{roomSeq:x12}"),
            s_room,
            roomSeq,
            modSeq,
            s_peer,
            Guid.Empty,
            MessageKind.User,
            Guid.Empty,
            body,
            [],
            false,
            1_700_000_000_000 + roomSeq,
            0,
            false);
}
