// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Chat.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>The client session carries polls between the socket, the local copy and the screens.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The session disposes its store; NSubstitute doubles hold nothing.")]
public sealed class SocketWorkspacePollTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-0000000000c1");
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000c2");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000c3");

    private static ChatPollSnapshot Poll(long version, int? mask, params int[] counts)
        => new(["Phở", "Cơm"], counts, counts.Sum(), false, false, 0, 0, version, mask);

    private static ChatMessageSnapshot Asking(ChatPollSnapshot poll)
        => new(s_message, s_room, 1, 1, s_me, Guid.Empty, MessageKind.User, Guid.Empty, "Ăn gì?", [], false, 1_700_000_000_000, 0, false, Poll: poll);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APushedState_IsKeptInTheMessage_WithoutMovingTheCursorOrLosingTheChoice(bool sqlite)
    {
        ISocketSession socket = CreateSocket(out Action<ChatTimelinePush> timeline, out Action<ChatPollPush> polls);
        string directory = Path.Combine(Path.GetTempPath(), "nx-poll-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        ILocalWorkspaceStore store = sqlite
            ? await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(directory, "cache.db")).ConfigureAwait(true)
            : new InMemoryLocalWorkspaceStore(ScopeKey);
        try
        {
            // Closed before the directory goes: Windows cannot delete an open database.
            await using (store.ConfigureAwait(true))
            {
                SocketWorkspaceSession session = CreateSession(socket, store);
                await using (session.ConfigureAwait(true))
                {
                    // Every change the session reports, in order.
                    System.Threading.Channels.Channel<PollItem> changes = System.Threading.Channels.Channel.CreateUnbounded<PollItem>();
                    session.PollChanged += (_, _, poll) => _ = changes.Writer.TryWrite(poll);
                    TaskCompletionSource received = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    session.MessageReceived += _ => received.TrySetResult();

                    timeline(new ChatTimelinePush(s_room, 1, RoomTimelineEventKind.MessageCreated, Asking(Poll(2, 1, 1, 0))));
                    await received.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                    long cursor = await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true);
                    Assert.Equal([1, 0], (await HeldAsync(store).ConfigureAwait(true)).Counts);

                    polls(new ChatPollPush(s_room, s_message, Poll(3, null, 3, 2)));
                    _ = await changes.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                    PollItem held = await HeldAsync(store).ConfigureAwait(true);
                    Assert.Equal([3, 2], held.Counts);
                    Assert.Equal(1, held.ViewerMask);

                    polls(new ChatPollPush(s_room, s_message, Poll(1, 2, 0, 1)));
                    _ = await changes.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                    Assert.Equal(3, (await HeldAsync(store).ConfigureAwait(true)).Version);
                    Assert.Equal(cursor, await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));

                    // A message that is not held is not made up from a poll state.
                    polls(new ChatPollPush(s_room, Guid.CreateVersion7(), Poll(4, null, 1, 1)));
                    _ = await changes.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                    _ = Assert.Single(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task VoteCloseReadAndList_GoToTheSocket_AndTheAnswersComeBack()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        Guid voter = Guid.CreateVersion7();
        Guid after = Guid.CreateVersion7();
        _ = socket.Polls.VoteAsync(s_room, s_message, 2, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, Poll(5, 2, 0, 1)));
        _ = socket.Polls.CloseAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Conflict);
        _ = socket.Polls.GetPollsAsync(s_room, Arg.Any<Guid[]>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<(Guid, ChatPollSnapshot)>)[(s_message, Poll(6, 1, 1, 0))]));
        _ = socket.Polls.ListVotersAsync(s_room, s_message, 1, after, ct: Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<ChatPollVoterSnapshot>)[new ChatPollVoterSnapshot(voter, "Lan", false)], true));

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            List<PollItem> changes = [];
            session.PollChanged += (room, message, poll) =>
            {
                Assert.Equal((s_room, s_message), (room, message));
                changes.Add(poll);
            };

            Assert.Equal(OpStatus.Ok, await session.VotePollAsync(s_room, s_message, 2).ConfigureAwait(true));
            Assert.Equal(2, Assert.Single(changes).ViewerMask);
            Assert.Equal(OpStatus.Conflict, await session.ClosePollAsync(s_room, s_message).ConfigureAwait(true));

            // Asked in requests the server accepts.
            Guid[] ids = [.. Enumerable.Range(0, 70).Select(static _ => Guid.CreateVersion7())];
            await session.RefreshPollsAsync(s_room, ids).ConfigureAwait(true);
            _ = await socket.Polls.Received(1).GetPollsAsync(s_room, Arg.Is<Guid[]>(a => a.Length == 50), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.Polls.Received(1).GetPollsAsync(s_room, Arg.Is<Guid[]>(a => a.Length == 20), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(6, changes[^1].Version);

            (OpStatus status, IReadOnlyList<PollVoterItem> voters, bool hasMore) = await session.ListPollVotersAsync(s_room, s_message, 1, after).ConfigureAwait(true);
            Assert.Equal((OpStatus.Ok, true), (status, hasMore));
            Assert.Equal(new PollVoterItem(voter, "Lan"), Assert.Single(voters));
        }
    }

    [Fact]
    public async Task Create_SendsEveryField_AndShowsTheMessageTheServerMade()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        Guid clientMessageId = Guid.CreateVersion7();
        DateTimeOffset end = new(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);
        _ = socket.Polls.CreatePollAsync(
                s_room,
                clientMessageId,
                "Ăn gì?",
                Arg.Is<string[]>(o => o.SequenceEqual(new[] { "Phở", "Cơm" })),
                true,
                true,
                end.ToUnixTimeMilliseconds(),
                Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, Asking(Poll(1, 0, 0, 0))));

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            List<ChatMessageItem> received = [];
            session.MessageReceived += received.Add;

            OpStatus status = await session
                .CreatePollAsync(s_room, clientMessageId, new NewPoll("Ăn gì?", ["Phở", "Cơm"], true, true, end))
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(["Phở", "Cơm"], Assert.Single(received).Poll!.Options);
            Assert.Null(Assert.Single(received).Poll!.ClosesAtUtc);
            Assert.Equal(["Phở", "Cơm"], (await HeldAsync(store).ConfigureAwait(true)).Options);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AStoredSnapshot_WithoutAMaskOrWithAnOlderPoll_KeepsWhatIsHeld(bool sqlite, bool older)
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-poll-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        ILocalWorkspaceStore store = sqlite
            ? await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(directory, "cache.db")).ConfigureAwait(true)
            : new InMemoryLocalWorkspaceStore(ScopeKey);
        try
        {
            // Closed before the directory goes: Windows cannot delete an open database.
            await using (store.ConfigureAwait(true))
            {
                StoredMessage held = WorkspaceModelMapper.MapStoredMessage(Asking(Poll(4, 1, 1, 0)), s_me, "Tôi", new LocalizationService());
                ChatPollSnapshot next = older ? Poll(2, 2, 0, 1) : Poll(5, null, 3, 2);
                StoredMessage incoming = WorkspaceModelMapper.MapStoredMessage(Asking(next) with { ModSeq = 9 }, s_me, "Tôi", new LocalizationService());

                await store.UpsertMessagesAsync(s_room, [held]).ConfigureAwait(true);
                await store.UpsertMessagesAsync(s_room, [incoming]).ConfigureAwait(true);

                PollItem poll = await HeldAsync(store).ConfigureAwait(true);
                Assert.Equal(1, poll.ViewerMask);
                Assert.Equal(older ? [1, 0] : [3, 2], poll.Counts);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<PollItem> HeldAsync(ILocalWorkspaceStore store)
        => Assert.Single(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).Poll!;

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

    private static ISocketSession CreateSocket(out Action<ChatTimelinePush> timeline, out Action<ChatPollPush> polls)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<ChatTimelinePush>? message = null;
        Action<ChatPollPush>? poll = null;
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Do<Action<ChatTimelinePush>>(cb => message = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.Polls.SubscribePollChanges(Arg.Do<Action<ChatPollPush>>(cb => poll = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.Rooms.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<Nx.Socket.Omnichannel.ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanges(Arg.Any<Action<Nx.Socket.Omnichannel.ConversationSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Nx.Socket.Omnichannel.SyncConversationsOutcome(OpStatus.Forbidden, []));
        timeline = p => message!(p);
        polls = p => poll!(p);
        return socket;
    }
}
