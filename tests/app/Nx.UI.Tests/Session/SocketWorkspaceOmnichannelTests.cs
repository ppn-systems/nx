// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Session;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; real sessions are disposed via await using.")]
public sealed partial class SocketWorkspaceOmnichannelTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d100");
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000d200");
    private static readonly Guid s_omni = Guid.Parse("01930000-0000-7000-8000-00000000d300");
    private static readonly Guid s_chatA = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_chatB = Guid.Parse("01930000-0000-7000-8000-00000000d002");

    [Fact]
    public async Task LoadRooms_ChatAndOmnichannelOk_ReturnsBothSectionsAndCachesBoth()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(3, rooms.Count);
            ConversationRoomItem omni = Assert.Single(rooms, r => r.Section == WorkspaceSection.Omnichannel);
            Assert.Equal(ConversationKind.ExternalCustomer, omni.Kind);
            Assert.Equal(ChannelKind.ZaloPersonal, omni.ExternalChannel);
            Assert.Equal(s_contact, omni.ChannelContactId);
            Assert.Equal(3, (await store.LoadRoomsAsync().ConfigureAwait(true)).Count);
        }
    }

    [Fact]
    public async Task LoadRooms_OmnichannelForbidden_ReturnsChatRoomsOnly()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Forbidden, []));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(2, rooms.Count);
            Assert.All(rooms, r => Assert.Equal(WorkspaceSection.InternalChat, r.Section));
        }
    }

    [Fact]
    public async Task LoadRooms_OmnichannelFails_KeepsCachedOmnichannelRooms()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);

            _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationsOutcome(OpStatus.Unavailable, []));
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(3, rooms.Count);
            Assert.Contains(rooms, r => r.RoomId == s_omni);
            Assert.Contains(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_omni);
        }
    }

    [Fact]
    public async Task LoadMessages_OmnichannelRoom_PagesUntilNotLimited()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, true, 2, [Msg(1, MessageDirection.Inbound), Msg(2, MessageDirection.Inbound)]));
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, 2, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, false, 3, [Msg(3, MessageDirection.Inbound)]));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> messages = await session.LoadMessagesAsync(s_omni).ConfigureAwait(true);

            Assert.Equal(3, messages.Count);
            // What changed below the newest page is not known for a channel room: the reload drops those rows.
            Assert.Null(session.SyncedChanges(s_omni));
            _ = await socket.ChannelMessages.Received(1).SyncConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.ChannelMessages.Received(1).SyncConversationAsync(s_omni, 2, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadMessages_OmnichannelRoom_NoCursor_AsksForTheNewestPageAndReadsTheStoreOnce()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, false, 1, [Msg(1, MessageDirection.Inbound)]));

        LoggedWorkspaceStore store = new();
        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            int loadsBefore = store.LoadMessagesCalls;
            _ = await session.LoadMessagesAsync(s_omni).ConfigureAwait(true);

            _ = await socket.ChannelMessages.Received(1).SyncConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(0, store.HighestRoomSeqCalls);
            Assert.Equal(1, store.LoadMessagesCalls - loadsBefore);
        }
    }

    [Fact]
    public async Task LoadMessages_OmnichannelRoom_CachedMessages_AsksForTheChangesAfterTheStoredCursor()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, 2, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, false, 3, [Msg(3, MessageDirection.Inbound)]));

        LoggedWorkspaceStore store = new();
        await store.ApplyConversationSyncAsync(
            s_omni,
            [
                new StoredMessage(Cached(1), 2, 0),
                new StoredMessage(Cached(2), 2, 0),
            ],
            2,
            replaceRoomMessages: false).ConfigureAwait(true);
        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            int loadsBefore = store.LoadMessagesCalls;
            IReadOnlyList<ChatMessageItem> messages = await session.LoadMessagesAsync(s_omni).ConfigureAwait(true);

            Assert.Equal(3, messages.Count);
            _ = await socket.ChannelMessages.Received(1).SyncConversationAsync(s_omni, 2, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(1, store.LoadMessagesCalls - loadsBefore);
        }
    }

    [Theory]
    [InlineData("recall")]
    [InlineData("delivery")]
    [InlineData("reaction")]
    [InlineData("erasure")]
    public async Task Reconnect_ChangedWhileOffline_UpdatesTheCachedMessageWithoutOpeningIt(string change)
    {
        ChannelMessageSnapshot sent = Msg(1, MessageDirection.Outbound, s_me) with { Body = "bí mật", ModSeq = 5 };
        ChannelMessageSnapshot changed = change switch
        {
            "recall" => sent with { IsRecalled = true, ModSeq = 9 },
            "delivery" => sent with { DeliveryState = DeliveryState.Failed, ModSeq = 9 },
            "reaction" => sent with { CustomerReaction = Reaction.Like, ModSeq = 9 },
            _ => sent with { Body = string.Empty, ModSeq = 9 },
        };
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 1) with { LastModSeq = 5 });
        ArrangePage(socket, after: 0, cursor: 5, sent);
        ArrangePage(socket, after: 5, cursor: 9, changed);

        string directory = Path.Combine(Path.GetTempPath(), "nx-change-" + Guid.NewGuid().ToString("N"));
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(directory, "workspace.db")).ConfigureAwait(true);
        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            await session.ChannelCatchUp.ConfigureAwait(true);
            _ = await session.LoadMessagesAsync(s_omni).ConfigureAwait(true);

            List<Guid> caughtUp = [];
            session.OmnichannelMessagesCaughtUp += caughtUp.Add;

            // The reconnect: the list says the conversation moved on; nothing opens it.
            ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 1) with { LastModSeq = 9 });
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            await session.ChannelCatchUp.ConfigureAwait(true);

            Assert.Equal([s_omni], caughtUp);
            ChatMessageItem cached = Assert.Single(await store.LoadMessagesAsync(s_omni, 10).ConfigureAwait(true));
            Assert.Equal(change == "recall", cached.IsRecalled);
            Assert.Equal(change is "recall" or "erasure" ? string.Empty : "bí mật", cached.Body);
            Assert.Equal(change == "delivery" ? MessageDeliveryState.Failed : MessageDeliveryState.Sent, cached.DeliveryState);
            Assert.Equal(change == "reaction" ? 1 : 0, cached.Reactions.Count);
            Assert.Equal(9, await store.GetHighestModSeqAsync(s_omni).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Reconnect_ConversationWithoutCachedMessagesOrChanges_IsNotSynced()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 1) with { LastModSeq = 5 });

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            await session.ChannelCatchUp.ConfigureAwait(true);

            _ = await socket.ChannelMessages.DidNotReceive()
                .SyncConversationAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(OpStatus.NotFound, 1)]
    [InlineData(OpStatus.Forbidden, 1)]
    [InlineData(OpStatus.RateLimited, 0)]
    public async Task Reconnect_ARefusedConversation_StopsTheCatchUpOnlyWhenRateLimited(OpStatus refusal, int syncsOfTheNext)
    {
        Guid next = Guid.Parse("01930000-0000-7000-8000-00000000f001");
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 1) with { LastModSeq = 5 }, Conv(next, lastSeq: 1) with { LastModSeq = 5 });
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, 1, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(refusal, false, 0, []));
        _ = socket.ChannelMessages.SyncConversationAsync(next, 1, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, false, 5, []));

        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        await store.ApplyConversationSyncAsync(s_omni, [new StoredMessage(Cached(1), 1, 0)], 1, replaceRoomMessages: true).ConfigureAwait(true);
        await store.ApplyConversationSyncAsync(
            next, [new StoredMessage(Cached(2) with { RoomId = next }, 1, 0)], 1, replaceRoomMessages: true).ConfigureAwait(true);
        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            await session.ChannelCatchUp.ConfigureAwait(true);

            _ = await socket.ChannelMessages.Received(syncsOfTheNext)
                .SyncConversationAsync(next, 1, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadMessages_MoreChangesThanItPagesThrough_TakesTheNewestPage()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 2000));
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => new SyncConversationOutcome(OpStatus.Ok, true, call.ArgAt<long>(1) + 1, []));
        ArrangePage(socket, after: 0, cursor: 5000, Msg(2000, MessageDirection.Inbound));

        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        await store.ApplyConversationSyncAsync(s_omni, [new StoredMessage(Cached(1), 1, 0)], 1, replaceRoomMessages: true).ConfigureAwait(true);
        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> messages = await session.LoadMessagesAsync(s_omni).ConfigureAwait(true);

            Assert.Equal(2000, Assert.Single(messages).RoomSeq);
            Assert.Equal(5000, await store.GetHighestModSeqAsync(s_omni).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApplyConversationSync_SkipsOlderThanCached_AndTheNewestPageDropsOlderState(bool sqlite)
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-change-" + Guid.NewGuid().ToString("N"));
        ILocalWorkspaceStore store = sqlite
            ? await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(directory, "workspace.db")).ConfigureAwait(true)
            : new InMemoryLocalWorkspaceStore(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            await store.ApplyConversationSyncAsync(s_omni, [new StoredMessage(Cached(10), 3, 0)], 3, replaceRoomMessages: true).ConfigureAwait(true);

            // A change to a message below the cached ones would leave a hole in the timeline.
            await store.ApplyConversationSyncAsync(
                s_omni, [new StoredMessage(Cached(2), 4, 0), new StoredMessage(Cached(11), 5, 0)], 5, replaceRoomMessages: false).ConfigureAwait(true);
            Assert.Equal([10L, 11L], (await store.LoadMessagesAsync(s_omni, 10).ConfigureAwait(true)).Select(static m => m.RoomSeq));
            Assert.Equal(5, await store.GetHighestModSeqAsync(s_omni).ConfigureAwait(true));

            // The newest page replaces what is not newer than it; a row pushed after it stays.
            await store.UpsertMessagesAsync(s_omni, [new StoredMessage(Cached(13), 9, 0)]).ConfigureAwait(true);
            await store.ApplyConversationSyncAsync(s_omni, [new StoredMessage(Cached(12), 6, 0)], 6, replaceRoomMessages: true).ConfigureAwait(true);
            Assert.Equal([12L, 13L], (await store.LoadMessagesAsync(s_omni, 10).ConfigureAwait(true)).Select(static m => m.RoomSeq));
        }
    }

    [Fact]
    public async Task Reconnect_CatchUpThatEndsAfterDisposal_RaisesNothing()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 2) with { LastModSeq = 5 });
        TaskCompletionSource<SyncConversationOutcome> page = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, 1, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(page.Task);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        await store.ApplyConversationSyncAsync(s_omni, [new StoredMessage(Cached(1), 1, 0)], 1, replaceRoomMessages: true).ConfigureAwait(true);

        SocketWorkspaceSession session = CreateSession(socket, store);
        List<Guid> caughtUp = [];
        session.OmnichannelMessagesCaughtUp += caughtUp.Add;
        _ = await session.LoadRoomsAsync().ConfigureAwait(true);
        ValueTask disposal = session.DisposeAsync();
        page.SetResult(new SyncConversationOutcome(OpStatus.Ok, false, 5, [Msg(2, MessageDirection.Inbound)]));
        await disposal.ConfigureAwait(true);

        Assert.Empty(caughtUp);
    }

    [Theory]
    [InlineData(OpStatus.NotFound)]
    [InlineData(OpStatus.Forbidden)]
    public async Task Reconnect_AFullListPageWithoutTheOpenConversation_KeepsItUntilItsOwnSyncRefusesIt(OpStatus refusal)
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 1));
        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            _ = await session.LoadMembersAsync(s_omni).ConfigureAwait(true);
            List<Guid> gone = [];
            session.OmnichannelConversationGone += gone.Add;

            ArrangeChannelRooms(socket, Page(0));
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Contains(rooms, r => r.RoomId == s_omni);
            Assert.Empty(gone);

            _ = socket.ChannelMessages.SyncConversationAsync(s_omni, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationOutcome(refusal, false, 0, []));
            _ = await session.LoadMessagesAsync(s_omni).ConfigureAwait(true);

            Assert.Equal([s_omni], gone);
            Assert.DoesNotContain(await session.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_omni);
        }
    }

    [Fact]
    public async Task Reconnect_FullPagesOfOtherConversations_KeepNoMoreThanTwoPages()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = [];
            for (int page = 0; page < 3; page++)
            {
                ArrangeChannelRooms(socket, Page(page));
                rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
            }

            Assert.Equal(400, rooms.Count(r => r.Section == WorkspaceSection.Omnichannel));
        }
    }

    [Fact]
    public async Task LoadMessages_ACustomersQuoteReply_CarriesTheQuotedMessage()
    {
        ChannelMessageSnapshot first = Msg(1, MessageDirection.Outbound, s_me);
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 2));
        ArrangePage(socket, 0, 2, first, Msg(2, MessageDirection.Inbound) with { QuotedMessageId = first.MessageId });
        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);

            List<ChatMessageItem> messages = [.. await session.LoadMessagesAsync(s_omni).ConfigureAwait(true)];

            Assert.Null(messages[0].QuoteReply);
            // The timeline takes the author and the text from the quoted row, found by this id.
            Assert.Equal(first.MessageId, messages[1].QuoteReply?.TargetMessageId);
            Assert.NotEmpty(messages[1].QuoteReply!.AuthorName);
            Assert.Empty(messages[1].QuoteReply!.Snippet);
        }
    }

    [Fact]
    public async Task LoadMessages_TellsAFailedLoadFromAnEmptyRoom()
    {
        Guid overseen = Guid.Parse("01930000-0000-7000-8000-00000000f002");
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 1));
        _ = socket.Oversee.ListOverseeRoomsAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new OverseeRoomsOutcome(OpStatus.Ok, false, [new OverseeRoomSnapshot(overseen, RoomKind.PublicChannel, "kênh", string.Empty, 1, 1, false)]));
        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            _ = await session.ListOverseeRoomsAsync(Guid.Empty).ConfigureAwait(true);

            foreach ((OpStatus status, bool failed) in new[] { (OpStatus.RateLimited, true), (OpStatus.Ok, false) })
            {
                _ = socket.Messages.SyncRoomAsync(s_chatA, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                    .Returns(new SyncRoomOutcome(status, false, []));
                _ = socket.ChannelMessages.SyncConversationAsync(s_omni, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                    .Returns(new SyncConversationOutcome(status, false, 0, []));
                _ = socket.Oversee.ReadOverseeRoomHistoryAsync(overseen, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                    .Returns(new OverseeHistoryOutcome(status, false, []));

                foreach (Guid roomId in new[] { s_chatA, s_omni, overseen })
                {
                    _ = await session.LoadMessagesAsync(roomId).ConfigureAwait(true);

                    Assert.Equal(failed, session.LastMessageLoadFailed(roomId));
                }
            }
        }
    }

    [Fact]
    public async Task CloseOverseeRooms_TheSessionNoLongerReadsTheRoomAsOverseen()
    {
        Guid overseen = Guid.Parse("01930000-0000-7000-8000-00000000f002");
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 1));
        _ = socket.Oversee.ListOverseeRoomsAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new OverseeRoomsOutcome(OpStatus.Ok, false, [new OverseeRoomSnapshot(overseen, RoomKind.PublicChannel, "kênh", string.Empty, 1, 1, true)]));
        _ = socket.Oversee.ReadOverseeRoomHistoryAsync(overseen, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new OverseeHistoryOutcome(OpStatus.Ok, false, []));
        _ = socket.Messages.SyncRoomAsync(overseen, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Forbidden, false, []));
        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            (_, _, IReadOnlyList<ConversationRoomItem> rooms) = await session.ListOverseeRoomsAsync(Guid.Empty).ConfigureAwait(true);
            Assert.True(Assert.Single(rooms).IsDeleted);
            _ = await session.LoadMessagesAsync(overseen).ConfigureAwait(true);

            session.CloseOverseeRooms();
            _ = await session.LoadMessagesAsync(overseen).ConfigureAwait(true);

            // Only the read before the close went the audited way.
            _ = socket.Oversee.Received(1).ReadOverseeRoomHistoryAsync(overseen, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        }
    }

    // A full page of conversations, different for every number.
    private static ConversationSnapshot[] Page(int number)
        => [.. Enumerable.Range(0, 200).Select(i => Conv(Guid.Parse($"01930000-0000-7000-8000-{(number * 1000) + i + 0x10000:x12}"), lastSeq: 1))];

    private static void ArrangePage(ISocketSession socket, long after, long cursor, params ChannelMessageSnapshot[] messages)
        => _ = socket.ChannelMessages.SyncConversationAsync(s_omni, after, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, false, cursor, messages));

    private static ChatMessageItem Cached(long seq) => new()
    {
        MessageId = Guid.Parse($"01930000-0000-7000-8000-{seq + 0xe000:x12}"),
        RoomId = s_omni,
        RoomSeq = seq,
        SenderId = s_contact,
        SenderName = "Khách",
        Body = $"m{seq}",
    };

    [Fact]
    public async Task MapMessage_InboundOutboundNote_SetsSenderAndNoteFlags()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.ChannelMessages.SyncConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(
                OpStatus.Ok,
                false,
                3,
                [
                    Msg(1, MessageDirection.Inbound),
                    Msg(2, MessageDirection.Outbound, s_me),
                    Msg(3, MessageDirection.InternalNote, s_me),
                ]));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ChatMessageItem> messages = [.. await session.LoadMessagesAsync(s_omni).ConfigureAwait(true)];

            ChatMessageItem inbound = messages.Single(m => m.RoomSeq == 1);
            Assert.Equal(s_contact, inbound.SenderId);
            Assert.False(inbound.IsMine);
            Assert.False(inbound.IsInternalNote);

            ChatMessageItem outbound = messages.Single(m => m.RoomSeq == 2);
            Assert.True(outbound.IsMine);
            Assert.Equal("Tôi", outbound.SenderName);
            Assert.False(outbound.IsInternalNote);

            ChatMessageItem note = messages.Single(m => m.RoomSeq == 3);
            Assert.True(note.IsMine);
            Assert.True(note.IsInternalNote);
        }
    }

    [Fact]
    public async Task SendMessage_OmnichannelNote_CallsAddInternalNote()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        Guid clientId = Guid.NewGuid();
        _ = socket.ChannelMessages.AddInternalNoteAsync(s_omni, clientId, "note", Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 4, 1_700_000_000_000));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            ChatMessageItem sent = await session.SendMessageAsync(s_omni, clientId, "note", null, true, [], false, []).ConfigureAwait(true);

            Assert.True(sent.IsInternalNote);
            Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
            _ = await socket.ChannelMessages.Received(1).AddInternalNoteAsync(s_omni, clientId, "note", Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.Messages.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default!, default, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendMessage_OmnichannelReply_CallsSendReply()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        Guid clientId = Guid.NewGuid();
        _ = socket.ChannelMessages.SendChannelMessageAsync(s_omni, clientId, "hi", Arg.Is<Guid?>(o => o == null), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 4, 1_700_000_000_000));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            ChatMessageItem sent = await session.SendMessageAsync(s_omni, clientId, "hi", null, false, [], false, []).ConfigureAwait(true);

            Assert.False(sent.IsInternalNote);
            _ = await socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_omni, clientId, "hi", Arg.Is<Guid?>(o => o == null), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendMessage_ChatRoomNote_StillThrowsNotSupported()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<NotSupportedException>(
                () => session.SendMessageAsync(s_chatA, Guid.NewGuid(), "x", null, true, [], false, [])).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MarkRead_OmnichannelRoom_CallsMarkConversationRead()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.Conversations.MarkConversationReadAsync(s_omni, 3, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            _ = await session.MarkReadAsync(s_omni, 3).ConfigureAwait(true);

            _ = await socket.Conversations.Received(1).MarkConversationReadAsync(s_omni, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.Messages.DidNotReceiveWithAnyArgs().MarkRoomReadAsync(default, default, default).ConfigureAwait(true);
            ConversationRoomItem cached = (await store.LoadRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == s_omni);
            Assert.Equal(3, cached.LastReadSeq);
            Assert.Equal(0, cached.UnreadCount);
        }
    }

    [Fact]
    public async Task SetAssignees_ServerForbidden_ReturnsForbiddenAndLeavesRoomUnchanged()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.Conversations.SetConversationAssigneesAsync(s_omni, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(OpStatus.Forbidden);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            (OpStatus status, IReadOnlyList<Guid> ids, string _) = await session
                .SetOmnichannelAssigneesAsync(s_omni, [s_me])
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
            Assert.Empty(ids);
            ConversationRoomItem cached = (await store.LoadRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == s_omni);
            Assert.Empty(cached.AssigneeMemberIds);
        }
    }

    private static readonly Guid s_locked = Guid.Parse("01930000-0000-7000-8000-00000000d101");
    private static readonly Guid s_added = Guid.Parse("01930000-0000-7000-8000-00000000d102");

    [Fact]
    public async Task SetAssignees_ConversationPushedDuringTheCall_KeepsThePushedAssignees()
    {
        ISocketSession socket = CreateSocket(out _, out Action<ConversationSnapshot> pushConv);
        ArrangeAssignment(socket);
        _ = socket.Conversations.SetConversationAssigneesAsync(s_omni, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                pushConv(Conv(s_omni, lastSeq: 3) with { AssigneeMemberIds = [s_added] });
                return Task.FromResult(OpStatus.Ok);
            });
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            (OpStatus status, IReadOnlyList<Guid> ids, string summary) = await session
                .SetOmnichannelAssigneesAsync(s_omni, [s_locked, s_added])
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal([s_added], ids);
            Assert.Equal("Thêm", summary);
            ConversationRoomItem cached = (await store.LoadRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == s_omni);
            Assert.Equal([s_added], cached.AssigneeMemberIds);
            Assert.Equal("Thêm", cached.AssigneeName);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetAssignees_NoPushOfThisConversationDuringTheCall_KeepsTheSentList(bool anotherIsPushed)
    {
        ISocketSession socket = CreateSocket(out _, out Action<ConversationSnapshot> pushConv);
        ArrangeAssignment(socket);
        _ = socket.Conversations.SetConversationAssigneesAsync(s_omni, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (anotherIsPushed)
                {
                    pushConv(Conv(s_chatA, lastSeq: 1));
                }

                return Task.FromResult(OpStatus.Ok);
            });
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            // A push from before the call says nothing about its result.
            pushConv(Conv(s_omni, lastSeq: 3) with { AssigneeMemberIds = [s_locked] });
            (OpStatus status, IReadOnlyList<Guid> ids, string summary) = await session
                .SetOmnichannelAssigneesAsync(s_omni, [s_locked, s_added])
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal([s_locked, s_added], ids);
            Assert.Equal("Khoá, Thêm", summary);
            ConversationRoomItem cached = (await store.LoadRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == s_omni);
            Assert.Equal([s_locked, s_added], cached.AssigneeMemberIds);
        }
    }

    [Fact]
    public async Task AssignmentPanel_AfterTheServerDroppedALockedAssignee_DoesNotShowOrSendThemAgain()
    {
        ISocketSession socket = CreateSocket(out _, out Action<ConversationSnapshot> pushConv);
        ArrangeAssignment(socket);
        List<IReadOnlyList<Guid>> sent = [];
        _ = socket.Conversations.SetConversationAssigneesAsync(s_omni, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sent.Add([.. call.Arg<IReadOnlyList<Guid>>()]);
                Guid[] stored = [.. sent[^1].Where(static id => id != s_locked)];
                pushConv(Conv(s_omni, lastSeq: 3) with { AssigneeMemberIds = stored });
                return Task.FromResult(OpStatus.Ok);
            });

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
            FakeActiveRoomContext context = new()
            {
                ActiveRoomId = s_omni,
                ActiveRoom = rooms.Single(r => r.RoomId == s_omni) with { AssigneeMemberIds = [s_locked], AssigneeName = "Khoá" },
                IsOmnichannelRoom = true,
            };
            OmnichannelAssignmentViewModel panel = new(
                session,
                new LocalizationService(),
                context,
                () => session.Account,
                () => true,
                updated => context.ActiveRoom = updated,
                _ => { },
                (_, _) => Assert.Fail("The assignment was refused."));
            panel.Show(context.ActiveRoom);
            await panel.NamesResolved.ConfigureAwait(true);

            await panel.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal([s_locked, s_me], sent[0]);
            Assert.Equal(s_me, Assert.Single(panel.AssignedAgents).MemberId);
            Assert.Equal([s_me], context.ActiveRoom.AssigneeMemberIds);

            await Assert.Single(panel.AssignedAgents).RemoveCommand.ExecuteAsync(null).ConfigureAwait(true);
            await panel.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal([s_me], sent[^1]);
        }
    }

    private static OrganizationMemberSnapshot Member(Guid id, string name) => new(id, name, "member@example.test");

    private static void ArrangeAssignment(ISocketSession socket)
    {
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.Members.DirectoryPageAsync()
            .Returns(NameDirectory.Page((OpStatus.Ok, [Member(s_locked, "Khoá"), Member(s_added, "Thêm")])));
    }

    [Fact]
    public async Task ConversationChangedPush_ExistingRoom_KeepsLocalReadState()
    {
        ISocketSession socket = CreateSocket(out Action<ChannelMessageSnapshot> pushMsg, out Action<ConversationSnapshot> pushConv);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 6, lastReadSeq: 5, unread: 1));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem? raised = null;
            session.OmnichannelConversationChanged += r => raised = r;

            pushMsg(Msg(7, MessageDirection.Inbound));
            pushMsg(Msg(8, MessageDirection.Inbound));
            pushConv(Conv(s_omni, lastSeq: 8, lastReadSeq: 0, unread: 0));

            Assert.NotNull(raised);
            Assert.Equal(5, raised.LastReadSeq);
            Assert.Equal(3, raised.UnreadCount);
        }
    }

    [Fact]
    public async Task ConversationChangedPush_NewRoom_RaisesOmnichannelConversationChanged()
    {
        ISocketSession socket = CreateSocket(out Action<ChannelMessageSnapshot> pushMsg, out Action<ConversationSnapshot> pushConv);
        ArrangeChatRooms(socket);

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            ConversationRoomItem? raised = null;
            session.OmnichannelConversationChanged += r => raised = r;

            pushMsg(Msg(1, MessageDirection.Inbound));
            pushMsg(Msg(2, MessageDirection.Inbound));
            pushConv(Conv(s_omni, lastSeq: 2, lastReadSeq: 0, unread: 0));

            Assert.NotNull(raised);
            Assert.Equal(s_omni, raised.RoomId);
            Assert.Equal(WorkspaceSection.Omnichannel, raised.Section);
            Assert.Equal(2, raised.UnreadCount);
            Assert.Equal(0, raised.LastReadSeq);
        }
    }

    [Fact]
    public async Task MessagePush_KnownRoom_RaisesMessageReceived()
    {
        ISocketSession socket = CreateSocket(out Action<ChannelMessageSnapshot> pushMsg, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, lastSeq: 3));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ChatMessageItem> received = [];
            session.MessageReceived += received.Add;

            pushMsg(Msg(4, MessageDirection.Inbound));
            pushMsg(new ChannelMessageSnapshot(
                Guid.NewGuid(), Guid.NewGuid(), 1, MessageDirection.Inbound, Guid.Empty, Guid.Empty, "unknown", Guid.Empty,
                string.Empty, string.Empty, 0, DeliveryState.None, 1_700_000_000_000, Guid.Empty, false, Reaction.None, Reaction.None));

            ChatMessageItem item = Assert.Single(received);
            Assert.Equal(s_omni, item.RoomId);
            Assert.Equal(4, item.RoomSeq);
        }
    }

    [Fact]
    public async Task PermissionsPush_ChangesTheAccountsRights_AndSaysSoOnlyWhenTheyDiffer()
    {
        SessionHarness h = new([OmnichannelPermissions.Read, "compliance.oversee.read"]);
        await using (h.ConfigureAwait(true))
        {
            List<bool> oversees = [];
            h.Session.OrganizationProfileChanged += () => oversees.Add(h.Session.Account.EffectivePermissions.Contains("compliance.oversee.read"));

            h.PushMemberPermissions("compliance.oversee.read", OmnichannelPermissions.Read);
            Assert.Empty(oversees);

            h.PushMemberPermissions(OmnichannelPermissions.Read);
            h.PushMemberPermissions(OmnichannelPermissions.Read, "compliance.oversee.read");

            Assert.Equal([false, true], oversees);
        }
    }

    [Fact]
    public async Task PermissionsChanged_UpdatesSetAndRaisesEvent()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<string[]>? permissionsPush = null;
        _ = socket.Roles.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(cb => permissionsPush = cb)).Returns(Substitute.For<IDisposable>());

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            // The descriptor carries no permissions: fail closed.
            Assert.False(session.OmnichannelPermissions.CanRead);
            List<OmnichannelPermissionSet> raised = [];
            session.OmnichannelPermissionsChanged += raised.Add;

            permissionsPush!([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);

            OmnichannelPermissionSet updated = Assert.Single(raised);
            Assert.True(updated.CanRead);
            Assert.True(updated.CanHandle);
            Assert.False(updated.CanAssign);
            Assert.Same(updated, session.OmnichannelPermissions);
        }
    }

    [Fact]
    public async Task PermissionsPush_SameGrants_RaisesNothingAndKeepsTheSet()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<string[]>? permissionsPush = null;
        _ = socket.Roles.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(cb => permissionsPush = cb)).Returns(Substitute.For<IDisposable>());

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            List<OmnichannelPermissionSet> raised = [];
            session.OmnichannelPermissionsChanged += raised.Add;

            permissionsPush!([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);
            _ = Assert.Single(raised);

            permissionsPush!([OmnichannelPermissions.Handle, OmnichannelPermissions.Read]);

            _ = Assert.Single(raised);
            Assert.True(session.OmnichannelPermissions.CanRead);
            Assert.True(session.OmnichannelPermissions.CanHandle);
        }
    }

    [Fact]
    public async Task PermissionsPush_ChangedGrants_RaisesExactlyOncePerChange()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<string[]>? permissionsPush = null;
        _ = socket.Roles.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(cb => permissionsPush = cb)).Returns(Substitute.For<IDisposable>());

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            List<OmnichannelPermissionSet> raised = [];
            session.OmnichannelPermissionsChanged += raised.Add;

            permissionsPush!([OmnichannelPermissions.Read]);
            permissionsPush!([OmnichannelPermissions.Read]);
            permissionsPush!([OmnichannelPermissions.Read, OmnichannelPermissions.Assign]);
            permissionsPush!([]);

            Assert.Equal(3, raised.Count);
            Assert.Equal([(true, false), (true, true), (false, false)], raised.Select(set => (set.CanRead, set.CanAssign)));
        }
    }

    [Fact]
    public async Task PermissionsPush_EmptyOverFailClosedStart_RaisesNothing()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<string[]>? permissionsPush = null;
        _ = socket.Roles.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(cb => permissionsPush = cb)).Returns(Substitute.For<IDisposable>());

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            List<OmnichannelPermissionSet> raised = [];
            session.OmnichannelPermissionsChanged += raised.Add;

            permissionsPush!([]);

            Assert.Empty(raised);
            Assert.False(session.OmnichannelPermissions.CanRead);
        }
    }

    [Fact]
    public async Task NewSessionForAnotherAccount_StartsWithItsOwnGrantsWithoutAnEvent()
    {
        ChannelSessionFixture first = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (first.ConfigureAwait(true))
        {
            ChannelSessionFixture second = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Assign);
            await using (second.ConfigureAwait(true))
            {
                int raised = 0;
                first.Session.OmnichannelPermissionsChanged += _ => raised++;
                second.Session.OmnichannelPermissionsChanged += _ => raised++;

                Assert.True(first.Session.OmnichannelPermissions.CanRead);
                Assert.False(first.Session.OmnichannelPermissions.CanAssign);
                Assert.True(second.Session.OmnichannelPermissions.CanRead);
                Assert.True(second.Session.OmnichannelPermissions.CanAssign);
                Assert.Equal(0, raised);
            }
        }
    }

    [Fact]
    public async Task ConversationChangedWithTagIds_MakesLoadLabelsReturnTagWithRoomId()
    {
        Guid tag = Guid.Parse("01930000-0000-7000-8000-00000000d777");
        ISocketSession socket = CreateSocket(out _, out Action<ConversationSnapshot> pushConversation);
        _ = socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>())
            .Returns(new ListTagsOutcome(OpStatus.Ok, [new TagSnapshot(tag, "VIP", 0xFFE53935, 0, false)]));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey), OmnichannelPermissions.Read);
        await using (session.ConfigureAwait(true))
        {
            pushConversation(Conv(s_omni, lastSeq: 3) with { TagIds = [tag] });

            ConversationLabelItem label = Assert.Single(await session.LoadOmnichannelLabelsAsync().ConfigureAwait(true));

            Assert.Equal(tag, label.LabelId);
            Assert.Equal(s_omni, Assert.Single(label.RoomIds));
        }
    }

    private static readonly Guid s_accountA = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_accountB = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_omniB = Guid.Parse("01930000-0000-7000-8000-00000000d301");

    [Fact]
    public async Task LoadRooms_AccountNeedsRelogin_MarksItsConversationsSendUnavailable_AndOthersAvailable()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA), Conv(s_omniB, 3, account: s_accountB));
        ArrangeAccounts(socket, false, Account(s_accountA, "A", ChannelAccountState.NeedsRelogin), Account(s_accountB, "B", ChannelAccountState.Active));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            ConversationRoomItem blocked = Assert.Single(rooms, r => r.RoomId == s_omni);
            ConversationRoomItem open = Assert.Single(rooms, r => r.RoomId == s_omniB);
            Assert.True(blocked.IsExternalSendUnavailable);
            Assert.Equal(s_accountA, blocked.ChannelAccountId);
            Assert.False(open.IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task LoadRooms_AccountListFails_RoomsStillLoad_AndAreSendAvailable()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        _ = socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns<ListChannelAccountsOutcome>(_ => throw new InvalidOperationException("down"));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            ConversationRoomItem room = Assert.Single(rooms, r => r.Section == WorkspaceSection.Omnichannel);
            Assert.False(room.IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task ChannelAccountPush_ToNeedsRelogin_RaisesConversationChangedWithSendUnavailable()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ArrangeAccounts(socket, false, Account(s_accountA, "A", ChannelAccountState.Active));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ConversationRoomItem> changed = [];
            session.OmnichannelConversationChanged += changed.Add;

            push(Account(s_accountA, "A", ChannelAccountState.NeedsRelogin));

            ConversationRoomItem room = Assert.Single(changed);
            Assert.Equal(s_omni, room.RoomId);
            Assert.True(room.IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task ChannelAccountPush_BackToActive_ClearsIt()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ArrangeAccounts(socket, false, Account(s_accountA, "A", ChannelAccountState.NeedsRelogin));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ConversationRoomItem> changed = [];
            session.OmnichannelConversationChanged += changed.Add;

            push(Account(s_accountA, "A", ChannelAccountState.Active));

            Assert.False(Assert.Single(changed).IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task SendReply_Unavailable_MarksRoomSendUnavailable()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        Guid clientId = Guid.NewGuid();
        _ = socket.ChannelMessages.SendChannelMessageAsync(s_omni, clientId, "hi", Arg.Is<Guid?>(o => o == null), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Unavailable, Guid.Empty, 0, 0));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ConversationRoomItem> changed = [];
            session.OmnichannelConversationChanged += changed.Add;

            ChatMessageItem sent = await session.SendMessageAsync(s_omni, clientId, "hi", null, false, [], false, []).ConfigureAwait(true);

            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            Assert.True(Assert.Single(changed).IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task AddInternalNote_WhileSendUnavailable_IsSentAndStaysOk()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ArrangeAccounts(socket, false, Account(s_accountA, "A", ChannelAccountState.NeedsRelogin));
        Guid clientId = Guid.NewGuid();
        _ = socket.ChannelMessages.AddInternalNoteAsync(s_omni, clientId, "note", Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 4, 1_700_000_000_000));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);

            ChatMessageItem note = await session.SendMessageAsync(s_omni, clientId, "note", null, true, [], false, []).ConfigureAwait(true);

            Assert.Equal(MessageDeliveryState.Sent, note.DeliveryState);
            _ = await socket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Notices_CallerCannotManage_AreAlwaysEmpty()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ArrangeAccounts(socket, false, Account(s_accountA, "A", ChannelAccountState.NeedsRelogin));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            push(Account(s_accountB, "B", ChannelAccountState.NeedsRelogin));

            Assert.Empty(await session.LoadChannelAccountNoticesAsync().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Notices_CallerCanManage_ListEveryAccountInNeedsRelogin()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ArrangeAccounts(
            socket,
            true,
            Account(s_accountB, "Beta", ChannelAccountState.NeedsRelogin),
            Account(s_accountA, "Alpha", ChannelAccountState.NeedsRelogin),
            Account(Guid.NewGuid(), "Fine", ChannelAccountState.Active),
            Account(Guid.NewGuid(), "Page", ChannelAccountState.NeedsRelogin) with { Kind = ChannelKind.FacebookPage });

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            List<IReadOnlyList<ChannelAccountNoticeItem>> raised = [];
            session.ChannelAccountNoticesChanged += raised.Add;
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);

            IReadOnlyList<ChannelAccountNoticeItem> notices = await session.LoadChannelAccountNoticesAsync().ConfigureAwait(true);
            Assert.Equal(["Alpha", "Beta", "Page"], [.. notices.Select(n => n.DisplayName)]);
            Assert.NotEmpty(raised);

            push(Account(s_accountB, "Beta", ChannelAccountState.Active));
            Assert.Equal(["Alpha", "Page"], [.. (await session.LoadChannelAccountNoticesAsync().ConfigureAwait(true)).Select(n => n.DisplayName)]);
        }
    }

    [Fact]
    public async Task NoReasonReachesUiModels()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ChannelAccountSnapshot withReason = Account(s_accountA, "A", ChannelAccountState.NeedsRelogin) with { StateReason = "session_expired" };
        ArrangeAccounts(socket, true, withReason);

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            List<ConversationRoomItem> produced = [];
            List<ChannelAccountNoticeItem> notices = [];
            session.OmnichannelConversationChanged += produced.Add;
            session.ChannelAccountNoticesChanged += notices.AddRange;
            produced.AddRange(await session.LoadRoomsAsync().ConfigureAwait(true));
            push(withReason with { State = ChannelAccountState.Active });
            push(withReason);
            notices.AddRange(await session.LoadChannelAccountNoticesAsync().ConfigureAwait(true));

            Assert.NotEmpty(notices);
            foreach (ConversationRoomItem room in produced)
            {
                string text = room.ToString() + System.Text.Json.JsonSerializer.Serialize(room);
                Assert.DoesNotContain("session_expired", text, StringComparison.Ordinal);
                Assert.DoesNotContain("NeedsRelogin", text, StringComparison.Ordinal);
            }

            foreach (ChannelAccountNoticeItem notice in notices)
            {
                string text = notice.ToString() + System.Text.Json.JsonSerializer.Serialize(notice);
                Assert.DoesNotContain("session_expired", text, StringComparison.Ordinal);
                Assert.DoesNotContain("NeedsRelogin", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task QuickReplyNames_FollowTheServer_AndAnErasedContactHasNone()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelContactSnapshot>? contact = null;
        _ = socket.ChannelContacts.SubscribeChannelContactChanged(Arg.Do<Action<ChannelContactSnapshot>>(cb => contact = cb)).Returns(Substitute.For<IDisposable>());
        ArrangeChatRooms(socket);
        ArrangeChannelRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ArrangeAccounts(socket, false, Account(s_accountA, "Cửa hàng", ChannelAccountState.Active));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            ConversationRoomItem loaded = (await session.LoadRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == s_omni);
            Assert.Equal("Khách", loaded.ContactName);
            Assert.Equal("Cửa hàng", session.FindChannelAccountName(s_accountA));
            Assert.Null(session.FindChannelAccountName(Guid.NewGuid()));
            ConversationRoomItem? raised = null;
            session.OmnichannelConversationChanged += r => raised = r;

            contact!(new ChannelContactSnapshot(s_contact, string.Empty, string.Empty));

            // The title keeps what it showed; the name, which a quick reply inserts, is gone.
            Assert.NotNull(raised);
            Assert.Equal("Khách", raised.Title);
            Assert.Equal(string.Empty, raised.ContactName);
        }
    }

    private static ChannelAccountSnapshot Account(Guid id, string name, ChannelAccountState state)
        => new(id, ChannelKind.ZaloPersonal, name, state, string.Empty, 0);

    private static void ArrangeAccounts(ISocketSession socket, bool canManage, params ChannelAccountSnapshot[] accounts)
        => _ = socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(new ListChannelAccountsOutcome(OpStatus.Ok, accounts, canManage));

    private static Action<ChannelAccountSnapshot> CaptureAccountPush(ISocketSession socket)
    {
        Action<ChannelAccountSnapshot>? callback = null;
        _ = socket.ChannelAccounts.SubscribeChannelAccountStatusChanges(Arg.Do<Action<ChannelAccountSnapshot>>(cb => callback = cb)).Returns(Substitute.For<IDisposable>());
        return account => callback!(account);
    }

    private static void ArrangeChatRooms(ISocketSession socket)
        => _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(new SyncRoomsOutcome(OpStatus.Ok, [ChatRoom(s_chatA), ChatRoom(s_chatB)]));

    private static void ArrangeChannelRooms(ISocketSession socket, params ConversationSnapshot[] conversations)
        => _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Ok, conversations));

    private static ChatRoomSummarySnapshot ChatRoom(Guid id)
        => new(id, RoomKind.PublicChannel, "Chat", string.Empty, Guid.Empty, 5, 1, RoomMemberRole.Member, 5, 0, 0, 0);

    private static ConversationSnapshot Conv(Guid id, long lastSeq, long lastReadSeq = 0, int unread = 0, Guid? account = null)
        => new(
            id,
            account ?? Guid.NewGuid(),
            ChannelKind.ZaloPersonal,
            s_contact,
            "Khách",
            Guid.Empty,
            lastSeq,
            lastReadSeq,
            unread,
            1_700_000_000_000,
            "preview",
            [],
            []);

    private static ChannelMessageSnapshot Msg(long seq, MessageDirection direction, Guid sender = default)
        => new(
            Guid.Parse($"01930000-0000-7000-8000-{seq + 0xe000:x12}"),
            s_omni,
            seq,
            direction,
            sender,
            Guid.Empty,
            $"m{seq}",
            Guid.Empty,
            string.Empty,
            string.Empty,
            0,
            DeliveryState.Sent,
            1_700_000_000_000 + seq,
            Guid.Empty,
            false,
            Reaction.None,
            Reaction.None);

    private static SocketWorkspaceSession CreateSession(ISocketSession socket, ILocalWorkspaceStore store, params string[] permissions)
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
                EffectivePermissions = new HashSet<string>(permissions),
            },
            socket,
            localStore: store);

    private static ISocketSession CreateSocket(out Action<ChannelMessageSnapshot> messagePush, out Action<ConversationSnapshot> conversationPush)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<ChannelMessageSnapshot>? msgCb = null;
        Action<ConversationSnapshot>? convCb = null;
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Rooms.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Do<Action<ChannelMessageSnapshot>>(cb => msgCb = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanges(Arg.Do<Action<ConversationSnapshot>>(cb => convCb = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.Members.DirectoryPageAsync()
            .Returns(NameDirectory.Page((OpStatus.Ok, [])));
        messagePush = m => msgCb!(m);
        conversationPush = c => convCb!(c);
        return socket;
    }
}
