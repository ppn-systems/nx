// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Conversations;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Rooms;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>What the member hid or cleared on another device leaves this one: its store, its pushes and its open timeline.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class SocketWorkspaceHiddenHistoryTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d201");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000d202");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d2aa");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000d2bb");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SyncWithNoNewMessage_RemovesRows_AlsoAfterARestart_AndLeavesAnUnchangedRoom()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nx-unseen-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "workspace.db");
        try
        {
            ISocketSession socket = CreateSocket(out _);
            _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>())
                .Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2), Snap(s_room, 3), Snap(s_room, 4)));
            _ = socket.Messages.SyncRoomAsync(s_other, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_other, Snap(s_other, 1)));
            _ = socket.Messages.SyncRoomAsync(s_room, 4, 200, 1, Arg.Any<CancellationToken>())
                .Returns(Ok(s_room) with { ClearedUpToSeq = 1, HiddenMessageIds = [Id(3)] });
            _ = socket.Messages.SyncRoomAsync(s_other, 1, 200, 1, Arg.Any<CancellationToken>()).Returns(Ok(s_other));

            SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            SocketWorkspaceSession session = CreateSession(socket, store);
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            _ = await session.LoadMessagesAsync(s_other).ConfigureAwait(true);

            // A reply this device sent keeps the text it quoted.
            ChatMessageItem reply = (await store.LoadMessagesAsync(s_room, 200).ConfigureAwait(true))[3];
            await store.UpsertMessagesAsync(s_room, [new StoredMessage(reply with { QuoteReply = new QuoteReplyPreview(Id(3), "An", "tin 3") }, 4, 0)]).ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> after = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            _ = await session.LoadMessagesAsync(s_other).ConfigureAwait(true);
            await session.DisposeAsync().ConfigureAwait(true);

            Assert.Equal([Id(2), Id(4)], after.Select(static m => m.MessageId));
            SqliteLocalWorkspaceStore reopened = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (reopened.ConfigureAwait(true))
            {
                IReadOnlyList<ChatMessageItem> rows = await reopened.LoadMessagesAsync(s_room, 200).ConfigureAwait(true);
                Assert.Equal([Id(2), Id(4)], rows.Select(static m => m.MessageId));
                Assert.Equal(string.Empty, rows[1].QuoteReply!.Snippet);
                Assert.Equal(2L, await reopened.GetLowestRoomSeqAsync(s_room).ConfigureAwait(true));
                Assert.Equal(Id(1, s_other), Assert.Single(await reopened.LoadMessagesAsync(s_other, 200).ConfigureAwait(true)).MessageId);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task HistoryHiddenPush_SyncsTheHeldRoomOnce_AndASecondPushRemovesNothing()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        InMemoryLocalWorkspaceStore store = new(ScopeKey, time);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2)));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(s_room) with { HiddenMessageIds = [Id(2)] });
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(
            OpStatus.Ok,
            [new ChatRoomSummarySnapshot(s_room, RoomKind.PublicChannel, "kenh", string.Empty, Guid.Empty, 2, 2, RoomMemberRole.Member, 2, 0, 0, 0)]));

        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        List<RoomHistoryRemoval> raised = [];
        session.HistoryRemoved += raised.Add;

        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);

        Assert.Equal(Id(1), Assert.Single(await store.LoadMessagesAsync(s_room, 200).ConfigureAwait(true)).MessageId);
        Assert.Contains(raised, r => r.MessageIds.SequenceEqual([Id(2)]));
        Assert.Contains(raised, r => r.Room?.RoomId == s_room);
        _ = await socket.Messages.Received(1).SyncRoomAsync(s_room, long.MaxValue, 200, 1, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);

        Assert.Equal(Id(1), Assert.Single(await store.LoadMessagesAsync(s_room, 200).ConfigureAwait(true)).MessageId);
        Assert.Equal(2, await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task HistoryHiddenPush_ForARoomNotHeld_DoesNotSyncIt()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
        await using SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey, time), time);

        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);

        _ = await socket.Messages.DidNotReceiveWithAnyArgs().SyncRoomAsync(default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task TooMuchGone_ReplacesTheRoom_AndNamesTheRowsTheViewsMustDrop()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        InMemoryLocalWorkspaceStore store = new(ScopeKey, time);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2), Snap(s_room, 3)));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, 1, Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, s_room, true, [Snap(s_room, 3)]));
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));

        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        List<RoomHistoryRemoval> raised = [];
        session.HistoryRemoved += raised.Add;

        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);

        Assert.Equal(Id(3), Assert.Single(await store.LoadMessagesAsync(s_room, 200).ConfigureAwait(true)).MessageId);
        RoomHistoryRemoval removal = Assert.Single(raised);
        Assert.Equal(2, removal.UpToSeq);
        Assert.Equal([Id(1), Id(2)], removal.MessageIds.Order());
    }

    [Fact]
    public async Task OpenTimeline_DropsTheRows_KeepsDraftAndPlace_AndASecondTimeChangesNothing()
    {
        FakeTimeProvider time = new(s_now);
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                ws.MessageComposer.ComposerText = "nháp";
                int placeKept = 0;
                ws.MessageTimeline.PlaceKeepingRequested += (_, change) =>
                {
                    placeKept++;
                    change();
                };
                MessageEntryViewModel[] before = [.. ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
                Guid gone = before[1].MessageId;
                RoomHistoryRemoval removal = new(ws.Room.ActiveRoomId, 0, [gone]);

                session.RemoveHistoryElsewhere(removal);

                MessageEntryViewModel[] after = [.. ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
                Assert.Equal(before.Select(static m => m.MessageId).Where(id => id != gone), after.Select(static m => m.MessageId));
                Assert.Equal("nháp", ws.MessageComposer.ComposerText);
                Assert.Equal(1, placeKept);

                session.RemoveHistoryElsewhere(removal);

                Assert.Equal(1, placeKept);
                Assert.Equal(after, ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
            }
        }
    }

    private static async Task PushAndWaitAsync(SocketWorkspaceSession session, Action<ChatRoomListPush> push, SignalingTimeProvider time)
    {
        TaskCompletionSource idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnIdle() => idle.TrySetResult();
        session.HiddenHistory.Idle += OnIdle;
        push(new ChatRoomListPush(s_room, RoomListChangeKind.HistoryHidden, 0, 0, 0));
        time.Advance(RoomListPushService.CoalesceDelay);
        await idle.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        session.HiddenHistory.Idle -= OnIdle;
    }

    private static Guid Id(long seq, Guid? room = null)
        => Guid.Parse($"01930000-0000-7000-8000-{(room == s_other ? 0x1000 + seq : seq):x12}");

    private static ChatMessageSnapshot Snap(Guid room, long seq)
        => new(Id(seq, room), room, seq, seq, s_peer, Guid.Empty, MessageKind.User, Guid.Empty, "tin " + seq, [], false, 1_700_000_000_000 + seq, 0, false);

    private static SyncRoomOutcome Ok(Guid room, params ChatMessageSnapshot[] messages)
        => new(OpStatus.Ok, room, false, messages);

    private static SocketWorkspaceSession CreateSession(ISocketSession socket, ILocalWorkspaceStore store, TimeProvider? time = null)
        => new(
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
            time: time,
            localStore: store);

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
        pushHandler = p => captured!(p);
        return socket;
    }
}
