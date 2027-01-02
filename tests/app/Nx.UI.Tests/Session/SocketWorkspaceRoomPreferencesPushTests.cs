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
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Rooms.RoomSettings;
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
        session.RoomPreferences.RoomPreferencesChanged += rooms => raised.TrySetResult(rooms);

        push(new ChatRoomListPush(s_room, RoomListChangeKind.MetadataUpdated, 0, 0));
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
        session.RoomPreferences.RoomReadStateUpdated += (id, seq, mentions) => raised.Add((id, seq, mentions));

        push(new ChatRoomListPush(s_room, RoomListChangeKind.ReadStateUpdated, 7, 3));

        Assert.Equal((s_room, 7L, 3), Assert.Single(raised));
        _ = await socket.Rooms.DidNotReceive().SyncRoomsAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LeftPush_RaisesRoomRemoved_AndSaysWhetherThisDeviceAsked(bool askedHere, bool dissolved)
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        _ = socket.Rooms.LeaveRoomAsync(s_room, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = socket.Rooms.DeleteRoomAsync(s_room, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        await using SocketWorkspaceSession session = CreateSession(socket, time);
        List<(Guid, bool)> removed = [];
        session.RoomPreferences.RoomRemoved += (id, own) => removed.Add((id, own));

        if (askedHere)
        {
            _ = dissolved
                ? await session.RoomManagement.DeleteRoomAsync(s_room).ConfigureAwait(true)
                : await session.RoomPreferences.LeaveRoomAsync(s_room).ConfigureAwait(true);
        }

        push(new ChatRoomListPush(s_room, RoomListChangeKind.Left, 0, 0));

        Assert.Equal((s_room, askedHere), Assert.Single(removed));
    }

    private static SocketWorkspaceSession CreateSession(ISocketSession socket, TimeProvider time)
        => new(
            TestAccounts.Descriptor(s_me),
            socket,
            time: time,
            localStore: MemoryStore.Open("0123456789abcdef", time));

    private static ISocketSession CreateSocket(out Action<ChatRoomListPush> pushHandler)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<ChatRoomListPush>? captured = null;
        _ = socket.Rooms.SubscribeRoomListChanged(Arg.Do<Action<ChatRoomListPush>>(cb => captured = cb));
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(
            OpStatus.Ok,
            [new ChatRoomSummarySnapshot(s_room, RoomKind.PublicChannel, "kenh", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0, IsPinned: true, NotifyLevel: NotifyLevel.None)]));
        pushHandler = p => captured!(p);
        return socket;
    }
}
