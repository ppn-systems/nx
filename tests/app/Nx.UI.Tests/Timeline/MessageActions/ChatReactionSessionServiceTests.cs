// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute.ExceptionExtensions;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Timeline;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Labels;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ChatReactionSessionServiceTests
{
    private const string ScopeKey = "0123456789abcdef";
    private const string Like = "\U0001F44D";
    private const string Heart = "\u2764\uFE0F";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000e003");

    [Fact]
    public async Task PickNewEmoji_CallsSetReactionAndReturnsUpdatedChips()
    {
        (ChatReactionSessionService service, IChatMessageSocketClient socket, LocalWorkspaceStore store) = await CreateAsync([]).ConfigureAwait(true);
        _ = socket.SetReactionAsync(s_room, s_message, Like, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        IReadOnlyList<ReactionSummaryItem> chips = (await service.ToggleAsync(s_room, s_message, Like, CancellationToken.None).ConfigureAwait(true)).Reactions;

        _ = await socket.Received(1).SetReactionAsync(s_room, s_message, Like, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        ReactionSummaryItem chip = Assert.Single(chips);
        Assert.Equal((Like, 1, true), (chip.Emoji, chip.Count, chip.ReactedByMe));
        IReadOnlyList<ChatMessageItem> stored = await store.LoadMessagesAsync(s_room, 50).ConfigureAwait(true);
        Assert.Equal(Like, Assert.Single(Assert.Single(stored).Reactions).Emoji);
    }

    [Fact]
    public async Task PickEmojiAlreadyMine_CallsRemoveReaction()
    {
        (ChatReactionSessionService service, IChatMessageSocketClient socket, _) = await CreateAsync([new ReactionSummaryItem(Like, 2, true), new ReactionSummaryItem(Heart, 1, false)]).ConfigureAwait(true);
        _ = socket.RemoveReactionAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        IReadOnlyList<ReactionSummaryItem> chips = (await service.ToggleAsync(s_room, s_message, Like, CancellationToken.None).ConfigureAwait(true)).Reactions;

        _ = await socket.Received(1).RemoveReactionAsync(s_room, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await socket.DidNotReceive().SetReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal([(Like, 1, false), (Heart, 1, false)], [.. chips.Select(static c => (c.Emoji, c.Count, c.ReactedByMe))]);
    }

    [Fact]
    public async Task PickDifferentEmoji_ReplacesMineAndAdjustsBothCounts()
    {
        (ChatReactionSessionService service, IChatMessageSocketClient socket, _) = await CreateAsync([new ReactionSummaryItem(Like, 1, true), new ReactionSummaryItem(Heart, 1, false)]).ConfigureAwait(true);
        _ = socket.SetReactionAsync(s_room, s_message, Heart, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        IReadOnlyList<ReactionSummaryItem> chips = (await service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None).ConfigureAwait(true)).Reactions;

        ReactionSummaryItem only = Assert.Single(chips);
        Assert.Equal((Heart, 2, true), (only.Emoji, only.Count, only.ReactedByMe));
    }

    [Fact]
    public async Task NonOkStatus_ReturnsCurrentChipsUnchanged()
    {
        ReactionSummaryItem[] current = [new ReactionSummaryItem(Heart, 1, false)];
        (ChatReactionSessionService service, IChatMessageSocketClient socket, LocalWorkspaceStore store) = await CreateAsync(current).ConfigureAwait(true);
        _ = socket.SetReactionAsync(s_room, s_message, Like, Arg.Any<CancellationToken>()).Returns(OpStatus.Conflict);

        IReadOnlyList<ReactionSummaryItem> chips = (await service.ToggleAsync(s_room, s_message, Like, CancellationToken.None).ConfigureAwait(true)).Reactions;

        ReactionChips.AssertSame(current, chips);
        IReadOnlyList<ChatMessageItem> stored = await store.LoadMessagesAsync(s_room, 50).ConfigureAwait(true);
        ReactionChips.AssertSame(current, Assert.Single(stored).Reactions);
    }

    [Fact]
    public async Task EmojiOutsideAllowlistOrUnknownMessage_SendsNothing()
    {
        (ChatReactionSessionService service, IChatMessageSocketClient socket, _) = await CreateAsync([]).ConfigureAwait(true);

        IReadOnlyList<ReactionSummaryItem> outside = (await service.ToggleAsync(s_room, s_message, "\U0001F600", CancellationToken.None).ConfigureAwait(true)).Reactions;
        IReadOnlyList<ReactionSummaryItem> unknown = (await service.ToggleAsync(s_room, s_other, Like, CancellationToken.None).ConfigureAwait(true)).Reactions;

        Assert.Empty(outside);
        Assert.Empty(unknown);
        _ = await socket.DidNotReceive().SetReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await socket.DidNotReceive().RemoveReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task StoreWriteFailure_DoesNotFailTheReaction()
    {
        IChatMessageSocketClient socket = Substitute.For<IChatMessageSocketClient>();
        _ = socket.SetReactionAsync(s_room, s_message, Like, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        ILocalWorkspaceStore store = Substitute.For<ILocalWorkspaceStore>();
        _ = store.LoadMessagesAsync(s_room, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message([])]));
        _ = store.UpsertMessagesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<StoredMessage>>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("disk full"));
        ChatReactionSessionService service = new(socket, store, 50);

        IReadOnlyList<ReactionSummaryItem> chips = (await service.ToggleAsync(s_room, s_message, Like, CancellationToken.None).ConfigureAwait(true)).Reactions;

        Assert.Equal(Like, Assert.Single(chips).Emoji);
    }

    [Fact]
    public async Task RouterSendsOmnichannelRoomsToChannelServiceAndInternalRoomsToChatService()
    {
        IChatMessageSocketClient chatSocket = Substitute.For<IChatMessageSocketClient>();
        _ = chatSocket.SetReactionAsync(s_room, s_message, Like, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        IChannelMessageSocketClient omniSocket = Substitute.For<IChannelMessageSocketClient>();
        LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await store.UpsertMessagesAsync(s_room, [new StoredMessage(Message([]), 0)]).ConfigureAwait(true);
        ChannelRoomStore rooms = new(store);
        Guid omniRoom = Guid.Parse("01930000-0000-7000-8000-00000000e0ff");
        _ = rooms.Restore(new ConversationRoomItem { RoomId = omniRoom, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.Direct, Title = "omni" });
        ReactionSessionService router = new(new ChannelReactionSessionService(omniSocket, rooms, store, 50), new ChatReactionSessionService(chatSocket, store, 50), rooms);

        IReadOnlyList<ReactionSummaryItem> internalChips = (await router.ToggleReactionAsync(s_room, s_message, Like, CancellationToken.None).ConfigureAwait(true)).Reactions;
        IReadOnlyList<ReactionSummaryItem> omniChips = (await router.ToggleReactionAsync(omniRoom, s_message, Like, CancellationToken.None).ConfigureAwait(true)).Reactions;

        Assert.Equal(Like, Assert.Single(internalChips).Emoji);
        Assert.Empty(omniChips);
        _ = await chatSocket.Received(1).SetReactionAsync(s_room, s_message, Like, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await omniSocket.DidNotReceive().SetChannelMessageReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Nx.Contracts.Omnichannel.Messages.Reaction>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARejectedReaction_IsARefusal_AndAnUnansweredOneThrows(bool timesOut)
    {
        (ChatReactionSessionService service, IChatMessageSocketClient socket, _) = await CreateAsync([]).ConfigureAwait(true);
        Exception failure = timesOut
            ? new TimeoutException()
            : new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);
        _ = socket.SetReactionAsync(default, default, default!, default).ThrowsAsyncForAnyArgs(failure);
        Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> Toggle()
            => service.ToggleAsync(s_room, s_message, Like, CancellationToken.None);

        if (timesOut)
        {
            _ = await Assert.ThrowsAsync<TimeoutException>(Toggle).ConfigureAwait(true);
        }
        else
        {
            Assert.Equal(OpStatus.Forbidden, (await Toggle().ConfigureAwait(true)).Status);
        }
    }

    private static ChatMessageItem Message(IReadOnlyList<ReactionSummaryItem> reactions)
        => new()
        {
            MessageId = s_message,
            RoomId = s_room,
            RoomSeq = 1,
            SenderId = Guid.Parse("01930000-0000-7000-8000-00000000e0a1"),
            SenderName = "Peer",
            Body = "hello",
            Reactions = reactions,
            ModSeq = 1,
            CreatedAtUtc = new DateTimeOffset(2026, 12, 19, 13, 0, 0, TimeSpan.Zero),
        };

    private static async Task<(ChatReactionSessionService Service, IChatMessageSocketClient Socket, LocalWorkspaceStore Store)> CreateAsync(IReadOnlyList<ReactionSummaryItem> reactions)
    {
        IChatMessageSocketClient socket = Substitute.For<IChatMessageSocketClient>();
        LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await store.UpsertMessagesAsync(s_room, [new StoredMessage(Message(reactions), 1)]).ConfigureAwait(false);
        return (new ChatReactionSessionService(socket, store, 50), socket, store);
    }
}

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; real sessions are disposed via await using.")]
public sealed class SocketWorkspaceReactionTests
{
    private const string ScopeKey = "0123456789abcdef";
    private const string Like = "\U0001F44D";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e101");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000e1a0");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000e1a1");

    [Fact]
    public async Task OfflineReactionDeliveredBySyncRoomDelta_UpdatesStoredRowChipsAndCursor()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Rooms.SubscribeRoomListChanged(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<Nx.Socket.Omnichannel.Messages.ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanged(Arg.Any<Action<Nx.Socket.Omnichannel.Conversations.ConversationSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Nx.Socket.Omnichannel.Conversations.SyncConversationsOutcome(OpStatus.Forbidden, []));
        ChatMessageSnapshot original = Snap(1, 1, []);
        ChatMessageSnapshot reacted = Snap(2, 1, [new ChatReactionSnapshot(Like, 1, false, [s_me])]);
        _ = socket.Messages.SyncRoomAsync(s_room, 0, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(new SyncRoomOutcome(OpStatus.Ok, false, [original]));
        _ = socket.Messages.SyncRoomAsync(s_room, 1, 200, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(new SyncRoomOutcome(OpStatus.Ok, false, [reacted]));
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
            },
            socket,
            localStore: store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> second = await session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            ChatMessageItem row = Assert.Single(second);
            ReactionSummaryItem chip = Assert.Single(row.Reactions);
            Assert.Equal((Like, 1, true), (chip.Emoji, chip.Count, chip.ReactedByMe));
            Assert.Equal(2, await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        }
    }

    private static ChatMessageSnapshot Snap(long modSeq, long roomSeq, IReadOnlyList<ChatReactionSnapshot> reactions)
        => new(
            Guid.Parse($"01930000-0000-7000-8000-{roomSeq + 0xe200:x12}"),
            s_room,
            roomSeq,
            modSeq,
            s_peer,
            Guid.Empty,
            MessageKind.User,
            Guid.Empty,
            "hello",
            [],
            false,
            1_700_000_000_000,
            0,
            false,
            Reactions: reactions);
}
