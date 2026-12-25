// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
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

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; real sessions are disposed via await using.")]
public sealed class SocketWorkspaceDeltaSyncTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000c100");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000c101");

    [Fact]
    public async Task FirstLoad_SyncsFromZero_SecondLoad_SyncsFromHighestModSeq()
    {
        ISocketSession socket = CreateSocket(out _);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(false, Snap(1, 1, "a"), Snap(2, 2, "b"), Snap(3, 3, "c")));
        _ = socket.Messages.SyncRoomAsync(s_room, 3, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Ok(false));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ChatMessageItem> first = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> second = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            Assert.Equal(3, first.Count);
            Assert.Equal(3, second.Count);
            _ = await socket.Messages.Received(1).SyncRoomAsync(s_room, 0, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.Messages.Received(1).SyncRoomAsync(s_room, 3, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("01930000-0000-7000-8000-00000000c100", true)]
    [InlineData("01930000-0000-7000-8000-00000000c101", false)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    public async Task APushedMessage_AnswersMe_WhenTheQuotedWriterIsMe(string quotedSender, bool answersMe)
    {
        ISocketSession socket = CreateSocket(out Action<ChatTimelinePush> push);
        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            List<ChatMessageItem> received = [];
            session.MessageReceived += received.Add;

            push(Push(Snap(1, 1, "a")) with { QuotedSenderMemberId = Guid.Parse(quotedSender) });

            Assert.Equal(answersMe, Assert.Single(received).RepliesToMe);
        }
    }

    [Fact]
    public async Task DeltaEdit_ReplacesLocalBody()
    {
        ISocketSession socket = CreateSocket(out _);
        ChatMessageSnapshot[] initial = [Snap(1, 1, "a"), Snap(2, 2, "b"), Snap(3, 3, "c")];
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Ok(false, initial));
        ChatMessageSnapshot edited = initial[1] with { ModSeq = 4, Body = "b-edited", EditedAtUnixMs = 5 };
        _ = socket.Messages.SyncRoomAsync(s_room, 3, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Ok(false, edited));

        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> second = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            Assert.Equal(3, second.Count);
            Assert.Equal("b-edited", second[1].Body);
            Assert.Equal(4, await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task LimitedReply_ReplacesRoomMessages()
    {
        ISocketSession socket = CreateSocket(out _);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(false, Snap(1, 1, "old-1"), Snap(2, 2, "old-2")));
        _ = socket.Messages.SyncRoomAsync(s_room, 2, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Ok(true, Snap(50, 9, "new-9"), Snap(51, 10, "new-10")));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> second = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            Assert.Equal(["new-9", "new-10"], [.. second.Select(static m => m.Body)]);
        }
    }

    [Fact]
    public async Task NetworkFailure_ReturnsCachedRoomsMessagesMembersLabels()
    {
        ISocketSession socket = CreateSocket(out _);
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(
            new SyncRoomsOutcome(OpStatus.Ok, [RoomSummary()]),
            new SyncRoomsOutcome(OpStatus.Unauthorized, []));
        _ = socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(
            Ok(false, Snap(1, 1, "a")),
            new SyncRoomOutcome(OpStatus.Unauthorized, s_room, false, []));
        _ = socket.Rooms.ListRoomMembersAsync(s_room, Arg.Any<CancellationToken>()).Returns(
            (OpStatus.Ok, (IReadOnlyList<RoomMemberSnapshot>)[new RoomMemberSnapshot(s_peer, "Peer", RoomMemberRole.Member, Guid.Empty)]),
            (OpStatus.Unauthorized, (IReadOnlyList<RoomMemberSnapshot>)[]));
        Guid labelId = Guid.Parse("01930000-0000-7000-8000-00000000c200");
        _ = socket.Labels.SyncConversationLabelsAsync(Arg.Any<CancellationToken>()).Returns(
            new SyncConversationLabelsOutcome(OpStatus.Ok, [new ConversationLabelSnapshot(labelId, "Quan trọng", 1, 0, [s_room])]),
            new SyncConversationLabelsOutcome(OpStatus.Unauthorized, []));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            _ = await session.LoadMembersAsync(s_room).ConfigureAwait(true);
            _ = await session.LoadLabelsAsync().ConfigureAwait(true);

            // Non-OK status.
            _ = Assert.Single(await session.LoadRoomsAsync().ConfigureAwait(true));
            _ = Assert.Single(await session.LoadMessagesAsync(s_room).ConfigureAwait(true));
            _ = Assert.Single(await session.LoadMembersAsync(s_room).ConfigureAwait(true));
            _ = Assert.Single(await session.LoadLabelsAsync().ConfigureAwait(true));

            // Thrown exception.
            _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns<SyncRoomsOutcome>(_ => throw new IOException("down"));
            _ = socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns<SyncRoomOutcome>(_ => throw new IOException("down"));
            _ = socket.Rooms.ListRoomMembersAsync(s_room, Arg.Any<CancellationToken>()).Returns<(OpStatus, IReadOnlyList<RoomMemberSnapshot>)>(_ => throw new IOException("down"));
            _ = socket.Labels.SyncConversationLabelsAsync(Arg.Any<CancellationToken>()).Returns<SyncConversationLabelsOutcome>(_ => throw new IOException("down"));

            _ = Assert.Single(await session.LoadRoomsAsync().ConfigureAwait(true));
            _ = Assert.Single(await session.LoadMessagesAsync(s_room).ConfigureAwait(true));
            _ = Assert.Single(await session.LoadMembersAsync(s_room).ConfigureAwait(true));
            _ = Assert.Single(await session.LoadLabelsAsync().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task TimelinePush_AdvancesHighestOnlyWhenContiguous()
    {
        string path = TempDbPath();
        try
        {
            ISocketSession socket = CreateSocket(out Action<ChatTimelinePush> push);
            SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await store.SeedCursorAsync(s_room, 3).ConfigureAwait(true);

            SocketWorkspaceSession session = CreateSession(socket, store);
            push(Push(Snap(4, 4, "four")));
            push(Push(Snap(6, 6, "six")));
            await session.DisposeAsync().ConfigureAwait(true);

            SqliteLocalWorkspaceStore reopened = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (reopened.ConfigureAwait(true))
            {
                Assert.Equal(4, await reopened.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
                Assert.Equal(2, (await reopened.LoadMessagesAsync(s_room, 200).ConfigureAwait(true)).Count);
            }
        }
        finally
        {
            DeleteDb(path);
        }
    }

    [Fact]
    public async Task DisposeAsync_KeepsWorkspaceDbFile()
    {
        string path = TempDbPath();
        try
        {
            ISocketSession socket = CreateSocket(out _);
            _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(Ok(false, Snap(1, 1, "a"), Snap(2, 2, "b")));
            SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);

            SocketWorkspaceSession session = CreateSession(socket, store);
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            await session.DisposeAsync().ConfigureAwait(true);

            Assert.True(File.Exists(path));
            SqliteLocalWorkspaceStore reopened = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (reopened.ConfigureAwait(true))
            {
                Assert.Equal(2, (await reopened.LoadMessagesAsync(s_room, 200).ConfigureAwait(true)).Count);
                Assert.Equal(2, await reopened.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
            }
        }
        finally
        {
            DeleteDb(path);
        }
    }

    private static string TempDbPath()
        => Path.Combine(Path.GetTempPath(), "nx-delta-" + Guid.NewGuid().ToString("N"), "workspace.db");

    private static void DeleteDb(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (dir is not null && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup.
            }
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
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<Nx.Socket.Omnichannel.ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanges(Arg.Any<Action<Nx.Socket.Omnichannel.ConversationSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Nx.Socket.Omnichannel.SyncConversationsOutcome(OpStatus.Forbidden, []));
        pushHandler = p => captured!(p);
        return socket;
    }

    private static SyncRoomOutcome Ok(bool limited, params ChatMessageSnapshot[] messages)
        => new(OpStatus.Ok, s_room, limited, messages);

    private static ChatTimelinePush Push(ChatMessageSnapshot message)
        => new(s_room, message.RoomSeq, RoomTimelineEventKind.MessageCreated, message);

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

    private static ChatRoomSummarySnapshot RoomSummary()
        => new(s_room, RoomKind.PublicChannel, "kênh", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0);
}
