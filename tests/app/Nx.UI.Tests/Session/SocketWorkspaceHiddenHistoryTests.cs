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
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.Tests.Fixtures;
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
            ChatMessageItem older = (await store.LoadMessagesAsync(s_room, 200).ConfigureAwait(true))[1];
            await store.UpsertMessagesAsync(s_room,
            [
                new StoredMessage(older with { QuoteReply = new QuoteReplyPreview(Guid.NewGuid(), "An", "đã xoá") }, 2, 0),
                new StoredMessage(reply with { QuoteReply = new QuoteReplyPreview(Id(3), "An", "tin 3") }, 4, 0),
            ]).ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> after = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            _ = await session.LoadMessagesAsync(s_other).ConfigureAwait(true);
            await session.DisposeAsync().ConfigureAwait(true);

            Assert.Equal([Id(2), Id(4)], after.Select(static m => m.MessageId));
            SqliteLocalWorkspaceStore reopened = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (reopened.ConfigureAwait(true))
            {
                IReadOnlyList<ChatMessageItem> rows = await reopened.LoadMessagesAsync(s_room, 200).ConfigureAwait(true);
                Assert.Equal([Id(2), Id(4)], rows.Select(static m => m.MessageId));
                Assert.All(rows, static m => Assert.Equal(string.Empty, m.QuoteReply!.Snippet));
                Assert.Equal([2L, 4L], (await reopened.GetRoomSeqsAsync(s_room).ConfigureAwait(true)).Values.Order());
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryHiddenPush_WhenTheStoreCannotWrite_ClearsTheScreen_AndTakesLaterPushes(bool diskRecovers)
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        LoggedWorkspaceStore store = new();
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2)));
        _ = socket.Messages.SyncRoomAsync(s_other, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_other, Snap(s_other, 1)));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(s_room) with { ClearedUpToSeq = 2 });
        _ = socket.Messages.SyncRoomAsync(s_other, long.MaxValue, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(s_other) with { ClearedUpToSeq = 1 });
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(Rooms("truoc"));

        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadRoomsAsync().ConfigureAwait(true);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        _ = await session.LoadMessagesAsync(s_other).ConfigureAwait(true);
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(Rooms("sau"));
        List<RoomHistoryRemoval> raised = [];
        session.HistoryRemoved += raised.Add;
        store.ThrowOnRemovals = true;
        store.ThrowOnUpsertRoom = true;

        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);

        Assert.Contains(raised, r => r.RoomId == s_room && r.UpToSeq == 2);
        Assert.Contains(raised, r => r.Room is { RoomId: var id, Title: "sau" } && id == s_room);
        store.ThrowOnRemovals = !diskRecovers;
        store.ThrowOnUpsertRoom = !diskRecovers;
        raised.Clear();

        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);
        Assert.Contains(raised, r => r.Room?.RoomId == s_room);
        await Push(session, push, time, s_other).Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.Contains(raised, r => r.RoomId == s_other && r.UpToSeq == 1);

        // Without the server, what the store could not remove stays hidden in this session.
        Assert.Empty(await session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns<SyncRoomsOutcome>(_ => throw new IOException("down"));
        IReadOnlyList<ConversationRoomItem> offline = await session.LoadRoomsAsync().ConfigureAwait(true);
        Assert.Equal("sau", offline.Single(r => r.RoomId == s_room).Title);
    }

    [Fact]
    public async Task AKeptRoomRow_IsDropped_WhenALaterWriteOfTheRowSucceeds()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        LoggedWorkspaceStore store = new();
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1)));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(s_room) with { ClearedUpToSeq = 1 });
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(Rooms("truoc"));
        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadRoomsAsync().ConfigureAwait(true);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(Rooms("giu"));
        store.ThrowOnUpsertRoom = true;
        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);

        // The disk recovers and the row is written again, by the same path or any other.
        store.ThrowOnUpsertRoom = false;
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(Rooms("moi"));
        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns<SyncRoomsOutcome>(_ => throw new IOException("down"));

        IReadOnlyList<ConversationRoomItem> offline = await session.LoadRoomsAsync().ConfigureAwait(true);
        Assert.Equal("moi", offline.Single(r => r.RoomId == s_room).Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnClear_WhenTheStoreCannotWrite_Succeeds_AndStaysHidden(bool forEveryone)
    {
        ISocketSession socket = CreateSocket(out _);
        LoggedWorkspaceStore store = new();
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2)));
        _ = socket.Rooms.ClearRoomHistoryAsync(s_room, 2, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = socket.Rooms.ClearRoomHistoryForEveryoneAsync(s_room, 2, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        await using SocketWorkspaceSession session = CreateSession(socket, store);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        store.ThrowOnRemovals = true;

        OpStatus status = forEveryone
            ? await session.ClearRoomHistoryForEveryoneAsync(s_room, 2).ConfigureAwait(true)
            : await session.ClearRoomHistoryAsync(s_room, 2).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Empty(await session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));
    }

    private static SyncRoomsOutcome Rooms(string name)
        => new(
            OpStatus.Ok,
            [
                new ChatRoomSummarySnapshot(s_room, RoomKind.PublicChannel, name, string.Empty, Guid.Empty, 2, 2, RoomMemberRole.Member, 2, 0, 0, 0),
                new ChatRoomSummarySnapshot(s_other, RoomKind.PublicChannel, name, string.Empty, Guid.Empty, 1, 1, RoomMemberRole.Member, 2, 0, 0, 0),
            ]);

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
        Assert.Equal(0, removal.UpToSeq);
        Assert.Equal([Id(1), Id(2)], removal.MessageIds.Order());
    }

    [Fact]
    public async Task EmptyLimitedPage_TakesEveryHeldRowOffTheStoreAndTheScreen()
    {
        ISocketSession socket = CreateSocket(out _);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2)));
        _ = socket.Messages.SyncRoomAsync(s_room, 2, 200, 1, Arg.Any<CancellationToken>()).Returns(new SyncRoomOutcome(OpStatus.Ok, s_room, true, []));
        await using SocketWorkspaceSession session = CreateSession(socket, store);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        List<RoomHistoryRemoval> raised = [];
        session.HistoryRemoved += raised.Add;

        Assert.Empty(await session.LoadMessagesAsync(s_room).ConfigureAwait(true));

        Assert.Equal([Id(1), Id(2)], Assert.Single(raised).MessageIds.Order());
    }

    [Fact]
    public async Task RowPushedWhileTheSyncIsOut_SurvivesALimitedAnswer()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        Action<ChatTimelinePush>? timeline = null;
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Do<Action<ChatTimelinePush>>(cb => timeline = cb)).Returns(Substitute.For<IDisposable>());
        InMemoryLocalWorkspaceStore store = new(ScopeKey, time);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<SyncRoomOutcome> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2), Snap(s_room, 3)));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, 1, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            asked.SetResult();
            return answer.Task;
        });
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));

        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        List<RoomHistoryRemoval> raised = [];
        session.HistoryRemoved += raised.Add;
        TaskCompletionSource idle = Push(session, push, time, s_room);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        TaskCompletionSource stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.MessageReceived += _ => stored.TrySetResult();
        timeline!(new ChatTimelinePush(s_room, 4, RoomTimelineEventKind.MessageCreated, Snap(s_room, 4)));
        await stored.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        answer.SetResult(new SyncRoomOutcome(OpStatus.Ok, s_room, true, [Snap(s_room, 3)]));
        await idle.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal([Id(3), Id(4)], (await store.LoadMessagesAsync(s_room, 200).ConfigureAwait(true)).Select(static m => m.MessageId));
        Assert.Equal([Id(1), Id(2)], Assert.Single(raised).MessageIds.Order());
    }

    [Fact]
    public async Task ShownHistoryRows_StayOnALimitedLoad_AndGoOnALimitedPush()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        InMemoryLocalWorkspaceStore store = new(ScopeKey, time);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 3)));
        _ = socket.Messages.GetRoomHistoryAsync(s_room, 3, 50, Arg.Any<CancellationToken>())
            .Returns(new RoomHistoryOutcome(OpStatus.Ok, s_room, false, [Snap(s_room, 1), Snap(s_room, 2)]));
        _ = socket.Messages.SyncRoomAsync(s_room, 3, 200, 1, Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, s_room, true, [Snap(s_room, 3), Snap(s_room, 4)]));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, 1, Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, s_room, true, [Snap(s_room, 4)]));
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));

        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        _ = await session.LoadRoomHistoryAsync(s_room, 3, 50).ConfigureAwait(true);
        List<RoomHistoryRemoval> raised = [];
        session.HistoryRemoved += raised.Add;

        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        Assert.Empty(raised);

        await PushAndWaitAsync(session, push, time).ConfigureAwait(true);

        RoomHistoryRemoval removal = Assert.Single(raised);
        Assert.Equal(0, removal.UpToSeq);
        Assert.Equal([Id(1), Id(2), Id(3)], removal.MessageIds.Order());
    }

    [Fact]
    public async Task PushThatArrivesDuringAFailingPass_IsStillServed()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        InMemoryLocalWorkspaceStore store = new(ScopeKey, time);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<SyncRoomOutcome> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1), Snap(s_room, 2)));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, 1, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                asked.SetResult();
                return first.Task;
            }

            second.SetResult();
            return Task.FromResult(Ok(s_room) with { HiddenMessageIds = [Id(2)] });
        });
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        _ = Push(session, push, time, s_room);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        push(new ChatRoomListPush(s_room, RoomListChangeKind.HistoryHidden, 0, 0, 0));
        int timers = time.TimersCreated;
        first.SetException(new IOException("timeout"));
        await time.WaitForTimersAsync(timers + 1).ConfigureAwait(true);
        time.Advance(RoomListPushService.CoalesceDelay);
        await second.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task OneRoomThatFails_LeavesTheOtherRoomsAndTheRoomList()
    {
        SignalingTimeProvider time = new(s_now);
        ISocketSession socket = CreateSocket(out Action<ChatRoomListPush> push);
        InMemoryLocalWorkspaceStore store = new(ScopeKey, time);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_room, Snap(s_room, 1)));
        _ = socket.Messages.SyncRoomAsync(s_other, 0, 200, 0, Arg.Any<CancellationToken>()).Returns(Ok(s_other, Snap(s_other, 1)));
        _ = socket.Messages.SyncRoomAsync(s_room, long.MaxValue, 200, 1, Arg.Any<CancellationToken>()).Returns<SyncRoomOutcome>(_ => throw new IOException("down"));
        _ = socket.Messages.SyncRoomAsync(s_other, long.MaxValue, 200, 1, Arg.Any<CancellationToken>())
            .Returns(Ok(s_other) with { HiddenMessageIds = [Id(1, s_other)] });
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
        await using SocketWorkspaceSession session = CreateSession(socket, store, time);
        _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        _ = await session.LoadMessagesAsync(s_other).ConfigureAwait(true);

        push(new ChatRoomListPush(s_room, RoomListChangeKind.HistoryHidden, 0, 0, 0));
        TaskCompletionSource idle = Push(session, push, time, s_other);
        await idle.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Empty(await store.LoadMessagesAsync(s_other, 200).ConfigureAwait(true));
        _ = await socket.Rooms.Received(1).SyncRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpenTimeline_EmptiesTheQuoteOfARemovedMessage_HeldOrNot()
    {
        const string Secret = "nội dung đã xoá";
        FakeTimeProvider time = new(s_now);
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                Guid room = ws.Room.ActiveRoomId;
                Guid other = ws.ConversationList.Conversations.First(c => c.RoomId != room).RoomId;
                Guid held = (await session.LoadMessagesAsync(other).ConfigureAwait(true))[0].MessageId;
                Guid notHeld = Guid.NewGuid();
                ChatMessageItem toHeld = await session.SendMessageAsync(other, Guid.NewGuid(), "a", new QuoteReplyPreview(held, "An", Secret), false, [], false, []).ConfigureAwait(true);
                ChatMessageItem toNotHeld = await session.SendMessageAsync(other, Guid.NewGuid(), "b", new QuoteReplyPreview(notHeld, "An", Secret), false, [], false, []).ConfigureAwait(true);
                await ws.SelectRoomAsync(other).ConfigureAwait(true);
                room = other;

                MessageEntryViewModel Row(Guid id) => ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == id);
                Assert.Equal(Secret, Row(toNotHeld.MessageId).QuoteSnippet);

                session.RemoveHistoryElsewhere(new RoomHistoryRemoval(room, 0, [held]));
                Assert.NotEqual(Secret, Row(toHeld.MessageId).QuoteSnippet);
                Assert.Equal(Secret, Row(toNotHeld.MessageId).QuoteSnippet);

                // A clear: the quoted message is not held, and may be one of the cleared ones.
                session.RemoveHistoryElsewhere(new RoomHistoryRemoval(room, 1, []));
                Assert.NotEqual(Secret, Row(toNotHeld.MessageId).QuoteSnippet);
            }
        }
    }

    [Fact]
    public async Task RoomFactsOlderThanTheReadPosition_KeepTheCounts()
    {
        FakeTimeProvider time = new(s_now);
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                Guid roomId = ws.Room.ActiveRoomId;
                ConversationRoomItem room = (await session.LoadRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == roomId);
                ConversationListItemViewModel Item() => ws.ConversationList.Conversations.Single(c => c.RoomId == roomId);
                int unread = Item().UnreadCount;
                int mentions = Item().MentionCount;

                ConversationRoomItem older = room with { LastSeq = room.LastSeq + 5, LastReadSeq = -1, UnreadCount = 7, MentionCount = 3 };
                session.RemoveHistoryElsewhere(new RoomHistoryRemoval(roomId, 0, [], older));

                Assert.Equal(unread, Item().UnreadCount);
                Assert.Equal(mentions, Item().MentionCount);
            }
        }
    }

    [Fact]
    public async Task ActingDevice_DeletesAndClears_WithoutLoadingTheRoomAgain()
    {
        FakeTimeProvider time = new(s_now);
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                int loads = session.MessageLoadCount;
                Assert.True(loads > 0);

                ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First(static m => m.DeleteForMeCommand is not null).DeleteForMeCommand!.Execute(null);
                await ws.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(ws.Room.RoomActions.Confirmation).ConfigureAwait(true);

                Assert.Equal(loads, session.MessageLoadCount);
            }
        }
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
        => await Push(session, push, time, s_room).Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

    // Pushes, ends the coalescing delay, and returns what completes when the pass is over.
    private static TaskCompletionSource Push(SocketWorkspaceSession session, Action<ChatRoomListPush> push, SignalingTimeProvider time, Guid room)
    {
        TaskCompletionSource idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.HiddenHistory.Idle += () => idle.TrySetResult();
        push(new ChatRoomListPush(room, RoomListChangeKind.HistoryHidden, 0, 0, 0));
        time.Advance(RoomListPushService.CoalesceDelay);
        return idle;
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
