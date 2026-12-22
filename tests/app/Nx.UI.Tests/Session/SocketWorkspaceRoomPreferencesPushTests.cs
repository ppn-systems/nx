// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Conversations;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Rooms;
using Xunit;

namespace Nx.UI.Tests.Session;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; the session is disposed via await using.")]
public sealed class SocketWorkspaceRoomPreferencesPushTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e101");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000f0aa");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MetadataUpdatedPush_RaisesRoomPreferencesChangedWithMappedRooms()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        await using SocketWorkspaceSession session = CreateSession(socket, time);
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.RoomPreferencesChanged += rooms => raised.TrySetResult(rooms);

        push(new ChatRoomListPush(s_room, RoomListChangeKind.MetadataUpdated, 0, 0, 2));
        time.Advance(RoomListPushService.CoalesceDelay);

        ConversationRoomItem room = Assert.Single(await raised.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
        Assert.Equal(s_room, room.RoomId);
        Assert.True(room.IsPinned);
        Assert.Equal(NotifyLevel.None, room.NotifyLevel);
    }

    [Fact]
    public async Task ReadStateUpdatedPush_StillRaisesRoomReadStateUpdated()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        await using SocketWorkspaceSession session = CreateSession(socket, time);
        List<(Guid, long, int)> raised = [];
        session.RoomReadStateUpdated += (id, seq, mentions) => raised.Add((id, seq, mentions));

        push(new ChatRoomListPush(s_room, RoomListChangeKind.ReadStateUpdated, 7, 3, 2));

        Assert.Equal((s_room, 7L, 3), Assert.Single(raised));
        _ = await socket.Rooms.DidNotReceive().SyncRoomsAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeftPush_RaisesRoomRemoved_AndSaysWhetherThisDeviceAsked(bool leftHere)
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        _ = socket.Rooms.LeaveRoomAsync(s_room, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        await using SocketWorkspaceSession session = CreateSession(socket, time);
        List<(Guid, bool)> removed = [];
        session.RoomRemoved += (id, own) => removed.Add((id, own));

        if (leftHere)
        {
            _ = await session.LeaveRoomAsync(s_room).ConfigureAwait(true);
        }

        push(new ChatRoomListPush(s_room, RoomListChangeKind.Left, 0, 0, 2));

        Assert.Equal((s_room, leftHere), Assert.Single(removed));
    }

    private static SocketWorkspaceSession CreateSession(ISocketSession socket, TimeProvider time)
        => new(
            new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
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
            time: time,
            localStore: new InMemoryLocalWorkspaceStore("0123456789abcdef", time));

    private static ISocketSession CreateSocket(out Action<ChatRoomListPush> pushHandler)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<ChatRoomListPush>? captured = null;
        _ = socket.Rooms.SubscribeRoomListChanges(Arg.Do<Action<ChatRoomListPush>>(cb => captured = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<Nx.Socket.Omnichannel.ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanges(Arg.Any<Action<Nx.Socket.Omnichannel.ConversationSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(
            OpStatus.Ok,
            [new ChatRoomSummarySnapshot(s_room, RoomKind.PublicChannel, "kenh", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0, IsPinned: true, NotifyLevel: NotifyLevel.None)]));
        pushHandler = p => captured!(p);
        return socket;
    }
}
