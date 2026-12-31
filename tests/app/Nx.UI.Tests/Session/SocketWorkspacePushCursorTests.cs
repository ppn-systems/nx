// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>
/// Characterizes the push-advanced delta-sync cursor under out-of-order pushes: a lower seq is never skipped
/// because the cursor only advances on a contiguous <c>ModSeq</c> and the delta sync restarts from it.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; real sessions are disposed via await using.")]
public sealed class SocketWorkspacePushCursorTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d100");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000d101");

    [Fact]
    public async Task PushSeq6BeforeSeq5_CursorEndsAt5_AndBothStored()
    {
        ISocketSession socket = CreateSocket(out Action<ChatTimelinePush> push);
        NotifyingStore store = new(new InMemoryLocalWorkspaceStore(ScopeKey));
        await store.Inner.SeedCursorAsync(s_room, 4).ConfigureAwait(true);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            Task getSignal = store.ArmPushProcessed();
            push(Push(Snap(6, 6, "six")));
            await getSignal.ConfigureAwait(true);
            Assert.Equal(4, await store.Inner.GetHighestModSeqAsync(s_room).ConfigureAwait(true));

            Task setSignal = store.ArmCursorAdvanced();
            push(Push(Snap(5, 5, "five")));
            await setSignal.ConfigureAwait(true);

            Assert.Equal(5, await store.Inner.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
            IReadOnlyList<ChatMessageItem> cached = await session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true);
            Assert.Equal([5L, 6L], [.. cached.Select(static m => m.RoomSeq)]);
        }
    }

    [Fact]
    public async Task PushSeq6Only_Seq5Lost_CursorStaysAt4_AndDeltaSyncRecoversSeq5()
    {
        ISocketSession socket = CreateSocket(out Action<ChatTimelinePush> push);
        NotifyingStore store = new(new InMemoryLocalWorkspaceStore(ScopeKey));
        await store.Inner.SeedCursorAsync(s_room, 4).ConfigureAwait(true);
        _ = socket.Messages.SyncRoomAsync(s_room, 4, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(false, Snap(5, 5, "five"), Snap(6, 6, "six")));

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            Task getSignal = store.ArmPushProcessed();
            push(Push(Snap(6, 6, "six")));
            await getSignal.ConfigureAwait(true);
            Assert.Equal(4, await store.Inner.GetHighestModSeqAsync(s_room).ConfigureAwait(true));

            IReadOnlyList<ChatMessageItem> loaded = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            _ = await socket.Messages.Received(1).SyncRoomAsync(s_room, 4, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(["five", "six"], [.. loaded.Select(static m => m.Body)]);
            Assert.Equal(6, await store.Inner.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task PushWithModSeqGap_CursorDoesNotAdvance_UntilDeltaSync()
    {
        ISocketSession socket = CreateSocket(out Action<ChatTimelinePush> push);
        NotifyingStore store = new(new InMemoryLocalWorkspaceStore(ScopeKey));
        await store.Inner.SeedCursorAsync(s_room, 2).ConfigureAwait(true);
        _ = socket.Messages.SyncRoomAsync(s_room, 2, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(false, Snap(4, 4, "four")));

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            Task getSignal = store.ArmPushProcessed();
            push(Push(Snap(4, 4, "four")));
            await getSignal.ConfigureAwait(true);
            Assert.Equal(2, await store.Inner.GetHighestModSeqAsync(s_room).ConfigureAwait(true));

            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            Assert.Equal(4, await store.Inner.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task PushContiguousMessage_UsesOneStoreCall_AndNoSeparateUpsertOrCursorCalls()
    {
        ISocketSession socket = CreateSocket(out Action<ChatTimelinePush> push);
        NotifyingStore store = new(new InMemoryLocalWorkspaceStore(ScopeKey));
        await store.Inner.SeedCursorAsync(s_room, 4).ConfigureAwait(true);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            Task processed = store.ArmPushProcessed();
            push(Push(Snap(5, 5, "five")));
            await processed.ConfigureAwait(true);

            Assert.Equal(1, store.PushedUpsertCalls);
            Assert.Equal(0, store.UpsertCalls);
            Assert.Equal(0, store.GetCursorCalls);
            Assert.Equal(5, await store.Inner.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task LoadMessages_DeltaPage_WritesMessagesAndCursorInOneStoreCall()
    {
        ISocketSession socket = CreateSocket(out _);
        NotifyingStore store = new(new InMemoryLocalWorkspaceStore(ScopeKey));
        await store.Inner.SeedCursorAsync(s_room, 4).ConfigureAwait(true);
        _ = socket.Messages.SyncRoomAsync(s_room, 4, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(false, Snap(5, 5, "five")));

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            Assert.Equal(1, store.ApplyRoomSyncCalls);
            Assert.Equal(0, store.UpsertCalls);
        }
    }

    private static SocketWorkspaceSession CreateSession(ISocketSession socket, ILocalWorkspaceStore store)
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
            localStore: store);

    private static ISocketSession CreateSocket(out Action<ChatTimelinePush> pushHandler)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<ChatTimelinePush>? captured = null;
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Do<Action<ChatTimelinePush>>(cb => captured = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.Rooms.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<Nx.Socket.Omnichannel.ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanges(Arg.Any<Action<Nx.Socket.Omnichannel.ConversationSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Nx.Socket.Omnichannel.SyncConversationsOutcome(OpStatus.Forbidden, []));
        pushHandler = p => captured!(p);
        return socket;
    }

    private static SyncRoomOutcome Ok(bool limited, params ChatMessageSnapshot[] messages)
        => new(OpStatus.Ok, limited, messages);

    private static ChatTimelinePush Push(ChatMessageSnapshot message)
        => new(message);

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

    /// <summary>Forwards to an in-memory store and lets a test await the next cursor read or write deterministically.</summary>
    private sealed class NotifyingStore : ILocalWorkspaceStore
    {
        private TaskCompletionSource? _processed;
        private TaskCompletionSource? _advanced;
        private int _pushedUpsertCalls;
        private int _upsertCalls;
        private int _getCursorCalls;
        private int _applyRoomSyncCalls;

        public NotifyingStore(InMemoryLocalWorkspaceStore inner) => this.Inner = inner;

        public InMemoryLocalWorkspaceStore Inner { get; }

        public event Action<ReleasedFiles>? FilesReleased
        {
            add => this.Inner.FilesReleased += value;
            remove => this.Inner.FilesReleased -= value;
        }

        public string ScopeKey => this.Inner.ScopeKey;

        public int PushedUpsertCalls => Volatile.Read(ref _pushedUpsertCalls);

        public int UpsertCalls => Volatile.Read(ref _upsertCalls);

        public int GetCursorCalls => Volatile.Read(ref _getCursorCalls);

        public int ApplyRoomSyncCalls => Volatile.Read(ref _applyRoomSyncCalls);

        public Task ArmPushProcessed()
        {
            _processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _processed.Task;
        }

        public Task ArmCursorAdvanced()
        {
            _advanced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _advanced.Task;
        }

        public Task UpdatePollAsync(Guid roomId, Guid messageId, PollItem poll, CancellationToken ct = default) => this.Inner.UpdatePollAsync(roomId, messageId, poll, ct);

        public Task UpdateChannelPollAsync(Guid roomId, Guid messageId, ChannelPollItem poll, CancellationToken ct = default) => this.Inner.UpdateChannelPollAsync(roomId, messageId, poll, ct);

        public async Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _pushedUpsertCalls);
            bool advanced = await this.Inner.UpsertPushedMessageAsync(roomId, message, ct).ConfigureAwait(false);
            if (advanced)
            {
                _ = Interlocked.Exchange(ref _advanced, null)?.TrySetResult();
            }

            _ = Interlocked.Exchange(ref _processed, null)?.TrySetResult();
            return advanced;
        }

        public Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _getCursorCalls);
            return this.Inner.GetHighestModSeqAsync(roomId, ct);
        }

        public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default) => this.Inner.LoadRoomsAsync(ct);

        public Task ReplaceRoomsAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default) => this.Inner.ReplaceRoomsAsync(rooms, ct);

        public IRoomListReplacement BeginRoomListReplacement() => this.Inner.BeginRoomListReplacement();

        public Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default) => this.Inner.UpsertRoomAsync(room, ct);

        public Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default) => this.Inner.RemoveRoomAsync(roomId, ct);

        public Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default) => this.Inner.DeleteMessageAsync(roomId, messageId, ct);

        public Task ClearRoomMessagesAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default) => this.Inner.ClearRoomMessagesAsync(roomId, upToRoomSeq, ct);

        public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default) => this.Inner.LoadMessagesAsync(roomId, limit, ct);

        public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default) => this.Inner.GetHighestRoomSeqAsync(roomId, ct);

        public Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _upsertCalls);
            return this.Inner.UpsertMessagesAsync(roomId, messages, ct);
        }

        public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _applyRoomSyncCalls);
            return this.Inner.ApplyRoomSyncAsync(roomId, messages, replaceRoomMessages, ct);
        }

        public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, RoomRemovals removals, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _applyRoomSyncCalls);
            return this.Inner.ApplyRoomSyncAsync(roomId, messages, replaceRoomMessages, removals, ct);
        }

        public Task<IReadOnlyDictionary<Guid, long>> GetRoomSeqsAsync(Guid roomId, CancellationToken ct = default) => this.Inner.GetRoomSeqsAsync(roomId, ct);

        public Task ApplyConversationSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, long cursor, bool replaceRoomMessages, CancellationToken ct = default)
            => this.Inner.ApplyConversationSyncAsync(roomId, messages, cursor, replaceRoomMessages, ct);

        public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default) => this.Inner.LoadMembersAsync(roomId, ct);

        public Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default) => this.Inner.ReplaceMembersAsync(roomId, members, ct);

        public Task<IReadOnlyList<MemberNameEntry>> LoadMemberNamesAsync(CancellationToken ct = default) => this.Inner.LoadMemberNamesAsync(ct);

        public Task SaveMemberNamesAsync(IReadOnlyList<MemberNameEntry> names, CancellationToken ct = default) => this.Inner.SaveMemberNamesAsync(names, ct);

        public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default) => this.Inner.LoadLabelsAsync(ct);

        public Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default) => this.Inner.ReplaceLabelsAsync(labels, ct);

        public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default) => this.Inner.LoadDraftsAsync(ct);

        public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default) => this.Inner.SaveDraftAsync(roomId, draft, ct);

        public Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default) => this.Inner.LoadKeptMessagesAsync(ct);

        public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default) => this.Inner.SaveKeptMessageAsync(kept, ct);

        public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default) => this.Inner.RemoveKeptMessageAsync(roomId, clientMessageId, ct);

        public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default) => this.Inner.LoadSavedAttachmentPathsAsync(ct);

        public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default) => this.Inner.SetSavedAttachmentPathAsync(messageId, localPath, ct);

        public ValueTask DisposeAsync() => this.Inner.DisposeAsync();
    }
}
