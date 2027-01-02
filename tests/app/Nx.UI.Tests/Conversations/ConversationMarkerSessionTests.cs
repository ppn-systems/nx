// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Labels;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Xunit;

namespace Nx.UI.Tests.Conversations;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; real sessions are disposed via await using.")]
public sealed class ConversationMarkerSessionTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000e100");
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000e200");
    private static readonly Guid s_omni = Guid.Parse("01930000-0000-7000-8000-00000000e300");
    private static readonly Guid s_chat = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnPush_AppliesPinMuteAndUnread_AndRaisesRoomChanged()
    {
        using Fixture f = await Fixture.StartAsync(Conv()).ConfigureAwait(true);
        long until = s_now.AddHours(2).ToUnixTimeMilliseconds();
        Task<ConversationRoomItem> raised = f.NextRoomChangedAsync();

        f.MarkerPush(new ConversationMarkerSnapshot(s_omni, true, until, true));

        ConversationRoomItem room = await raised.ConfigureAwait(true);
        Assert.True(room.IsPinned);
        Assert.True(room.IsMuted);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(until), room.MutedUntilUtc);
        Assert.True(room.IsMarkedUnread);
    }

    [Fact]
    public async Task OnPush_ForeverMute_MapsToMaxValue_AndZeroClearsIt()
    {
        using Fixture f = await Fixture.StartAsync(Conv()).ConfigureAwait(true);
        Task<ConversationRoomItem> first = f.NextRoomChangedAsync();
        f.MarkerPush(new ConversationMarkerSnapshot(s_omni, false, -1, false));
        ConversationRoomItem forever = await first.ConfigureAwait(true);
        Assert.Equal(DateTimeOffset.MaxValue, forever.MutedUntilUtc);
        Assert.True(forever.IsMuted);

        Task<ConversationRoomItem> second = f.NextRoomChangedAsync();
        f.MarkerPush(new ConversationMarkerSnapshot(s_omni, false, 0, false));
        ConversationRoomItem cleared = await second.ConfigureAwait(true);
        Assert.Null(cleared.MutedUntilUtc);
        Assert.False(cleared.IsMuted);
    }

    [Fact]
    public async Task ApplyPreference_PinOnly_SendsOnePinCall_NoMuteCall()
    {
        using Fixture f = await Fixture.StartAsync(Conv()).ConfigureAwait(true);

        OpStatus status = await f.Session.SetRoomPreferenceAsync(s_omni, true, 0, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await f.Socket.Conversations.Received(1).SetConversationMarkerAsync(s_omni, ConversationMarkerKind.Pin, true, 0, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Conversations.DidNotReceive().SetConversationMarkerAsync(s_omni, ConversationMarkerKind.Mute, Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ApplyPreference_MuteForever_SendsMuteEnabledWithMinusOne()
    {
        using Fixture f = await Fixture.StartAsync(Conv()).ConfigureAwait(true);

        OpStatus status = await f.Session.SetRoomPreferenceAsync(s_omni, false, -1, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await f.Socket.Conversations.Received(1).SetConversationMarkerAsync(s_omni, ConversationMarkerKind.Mute, true, -1, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Conversations.DidNotReceive().SetConversationMarkerAsync(s_omni, ConversationMarkerKind.Pin, Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ApplyPreference_Unmute_SendsMuteDisabledWithZero()
    {
        using Fixture f = await Fixture.StartAsync(Conv(mutedUntilUnixMs: -1)).ConfigureAwait(true);

        OpStatus status = await f.Session.SetRoomPreferenceAsync(s_omni, false, 0, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await f.Socket.Conversations.Received(1).SetConversationMarkerAsync(s_omni, ConversationMarkerKind.Mute, false, 0, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ApplyPreference_NothingChanged_SendsNoCall()
    {
        using Fixture f = await Fixture.StartAsync(Conv(pinned: true)).ConfigureAwait(true);

        OpStatus status = await f.Session.SetRoomPreferenceAsync(s_omni, true, 0, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await f.Socket.Conversations.DidNotReceive().SetConversationMarkerAsync(Arg.Any<Guid>(), Arg.Any<ConversationMarkerKind>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ApplyPreference_ServerRefuses_ReturnsStatus_AndLeavesRoomUnchanged()
    {
        using Fixture f = await Fixture.StartAsync(Conv()).ConfigureAwait(true);
        _ = f.Socket.Conversations.SetConversationMarkerAsync(Arg.Any<Guid>(), Arg.Any<ConversationMarkerKind>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(OpStatus.Forbidden);

        OpStatus status = await f.Session.SetRoomPreferenceAsync(s_omni, true, -1, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        _ = await f.Socket.Conversations.Received(1).SetConversationMarkerAsync(Arg.Any<Guid>(), Arg.Any<ConversationMarkerKind>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        ConversationRoomItem room = Assert.Single(await f.Store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_omni);
        Assert.False(room.IsPinned);
        Assert.False(room.IsMuted);
    }

    [Fact]
    public async Task SetManualUnread_Ok_SetsFlag()
    {
        using Fixture f = await Fixture.StartAsync(Conv()).ConfigureAwait(true);

        OpStatus status = await f.Session.CustomerConversations.SetOmnichannelManualUnreadAsync(s_omni, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await f.Socket.Conversations.Received(1).SetConversationMarkerAsync(s_omni, ConversationMarkerKind.ManualUnread, true, 0, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.True(Assert.Single(await f.Store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_omni).IsMarkedUnread);
    }

    [Fact]
    public async Task LoadRooms_SnapshotWithMarkers_MapsPinMuteAndUnread()
    {
        long until = s_now.AddDays(1).ToUnixTimeMilliseconds();
        using Fixture f = await Fixture.StartAsync(Conv(pinned: true, mutedUntilUnixMs: until, manualUnread: true)).ConfigureAwait(true);

        ConversationRoomItem room = Assert.Single(f.Rooms, r => r.RoomId == s_omni);

        Assert.True(room.IsPinned);
        Assert.True(room.IsMuted);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(until), room.MutedUntilUtc);
        Assert.True(room.IsMarkedUnread);
    }

    [Fact]
    public async Task LoadRooms_SnapshotForeverMute_MapsToMaxValue()
    {
        using Fixture f = await Fixture.StartAsync(Conv(mutedUntilUnixMs: -1)).ConfigureAwait(true);

        ConversationRoomItem room = Assert.Single(f.Rooms, r => r.RoomId == s_omni);

        Assert.Equal(DateTimeOffset.MaxValue, room.MutedUntilUtc);
    }

    [Fact]
    public async Task ConversationPush_UsesThePushedMarkers_NotTheOldOnes()
    {
        using Fixture f = await Fixture.StartAsync(Conv(pinned: true, mutedUntilUnixMs: -1)).ConfigureAwait(true);
        Task<ConversationRoomItem> raised = f.NextRoomChangedAsync();

        f.ConversationPush(Conv(pinned: false, mutedUntilUnixMs: 0, manualUnread: true));

        ConversationRoomItem room = await raised.ConfigureAwait(true);
        Assert.False(room.IsPinned);
        Assert.False(room.IsMuted);
        Assert.Null(room.MutedUntilUtc);
        Assert.True(room.IsMarkedUnread);
    }

    [Fact]
    public async Task SetRoomPreference_ForInternalRoom_StillUsesTheChatPacket()
    {
        using Fixture f = await Fixture.StartAsync(Conv()).ConfigureAwait(true);

        _ = await f.Session.SetRoomPreferenceAsync(s_chat, true, 0, false).ConfigureAwait(true);

        _ = await f.Socket.Rooms.Received(1).SetRoomPreferenceAsync(s_chat, true, 0, false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Conversations.DidNotReceive().SetConversationMarkerAsync(Arg.Any<Guid>(), Arg.Any<ConversationMarkerKind>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static ConversationSnapshot Conv(bool pinned = false, long mutedUntilUnixMs = 0, bool manualUnread = false)
        => new(
            s_omni,
            Guid.NewGuid(),
            ChannelKind.ZaloPersonal,
            s_contact,
            "Khách",
            Guid.Empty,
            3,
            0,
            0,
            1_700_000_000_000,
            "preview",
            [],
            [],
            Pinned: pinned,
            MutedUntilUnixMs: mutedUntilUnixMs,
            ManualUnread: manualUnread);

    private sealed class Fixture : IDisposable
    {
        private Action<ConversationMarkerSnapshot>? _markerCb;
        private Action<ConversationSnapshot>? _conversationCb;

        private Fixture(ISocketSession socket, LocalWorkspaceStore store, SocketWorkspaceSession session, IReadOnlyList<ConversationRoomItem> rooms)
        {
            this.Socket = socket;
            this.Store = store;
            this.Session = session;
            this.Rooms = rooms;
        }

        public ISocketSession Socket { get; }

        public LocalWorkspaceStore Store { get; }

        public SocketWorkspaceSession Session { get; }

        public IReadOnlyList<ConversationRoomItem> Rooms { get; }

        public static async Task<Fixture> StartAsync(ConversationSnapshot conversation)
        {
            ISocketSession socket = Substitute.For<ISocketSession>();
            Action<ConversationMarkerSnapshot>? markerCb = null;
            Action<ConversationSnapshot>? conversationCb = null;
            _ = socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Rooms.SubscribeRoomListChanged(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action>()).Returns(Substitute.For<IDisposable>());
            _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Conversations.SubscribeConversationChanged(Arg.Do<Action<ConversationSnapshot>>(cb => conversationCb = cb)).Returns(Substitute.For<IDisposable>());
            _ = socket.Conversations.SubscribeConversationMarkerChanged(Arg.Do<Action<ConversationMarkerSnapshot>>(cb => markerCb = cb)).Returns(Substitute.For<IDisposable>());
            _ = socket.Members.DirectoryPageAsync()
                .Returns(NameDirectory.Page((OpStatus.Ok, [])));
            _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
                .Returns(new SyncRoomsOutcome(OpStatus.Ok, [new ChatRoomSummarySnapshot(s_chat, RoomKind.PublicChannel, "Chat", string.Empty, Guid.Empty, 5, 1, RoomMemberRole.Member, 5, 0, 0, 0)]));
            _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationsOutcome(OpStatus.Ok, [conversation]));
            _ = socket.Conversations.SetConversationMarkerAsync(Arg.Any<Guid>(), Arg.Any<ConversationMarkerKind>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);
            _ = socket.Rooms.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);

            LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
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
                    EffectivePermissions = new HashSet<string>(),
                },
                socket,
                time: new FakeTimeProvider(s_now),
                localStore: store);
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
            return new Fixture(socket, store, session, rooms) { _markerCb = markerCb, _conversationCb = conversationCb };
        }

        public void MarkerPush(ConversationMarkerSnapshot snapshot) => _markerCb!(snapshot);

        public void ConversationPush(ConversationSnapshot snapshot) => _conversationCb!(snapshot);

        public Task<ConversationRoomItem> NextRoomChangedAsync()
        {
            TaskCompletionSource<ConversationRoomItem> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            void Handler(ConversationRoomItem room)
            {
                this.Session.CustomerConversations.OmnichannelConversationChanged -= Handler;
                _ = tcs.TrySetResult(room);
            }

            this.Session.CustomerConversations.OmnichannelConversationChanged += Handler;
            return tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public void Dispose() => _ = this.Session.DisposeAsync().AsTask();
    }
}
