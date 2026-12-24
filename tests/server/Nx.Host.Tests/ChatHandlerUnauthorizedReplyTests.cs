// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Chat;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Board.S2C;
using Nx.Contracts.Chat.Contacts.C2S;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Labels.S2C;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Oversee.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Handlers.Chat;
using Nx.Handlers.Session;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Pins the Unauthorized reply (status, echoed ids, empty/default payload) of every chat reply-bearing handler.</summary>
public sealed class ChatHandlerUnauthorizedReplyTests
{
    private static ulong s_nextConnectionId = 7_000UL;

    private static ConnectionRegistry NewRegistry() => new RealtimeTestKit().Registry;

    private static async Task<TOut> RunAsync<TRequest, TReply, TOut>(
        Action<TRequest> configure,
        Func<IPacketContext<TRequest>, ValueTask> handle,
        Func<TReply, TOut> project)
        where TRequest : class, IPacket, IDisposable, new()
        where TReply : class, IPacket
    {
        using TRequest packet = new();
        configure(packet);
        IConnection anonymous = Substitute.For<IConnection>();
        _ = anonymous.ConnectionId.Returns(Interlocked.Increment(ref s_nextConnectionId));

        TOut? captured = default;
        bool replied = false;
        IPacketSender sender = Substitute.For<IPacketSender>();
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        sender.When(x => x.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()))
            .Do(ci =>
            {
                captured = project((TReply)ci.Arg<IPacket>());
                replied = true;
            });
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(ValueTask.CompletedTask);
#pragma warning restore CA2012

        IPacketContext<TRequest> context = Substitute.For<IPacketContext<TRequest>>();
        _ = context.Sender.Returns(sender);
        _ = context.Connection.Returns(anonymous);
        _ = context.CancellationToken.Returns(CancellationToken.None);
        _ = context.Packet.Returns(packet);

        await handle(context).ConfigureAwait(false);

        Assert.True(replied, "handler did not reply");
        return captured!;
    }

    private static void AssertNoServiceCalls(params object[] services)
    {
        foreach (object service in services)
        {
            Assert.Empty(service.ReceivedCalls());
        }
    }

    [Fact]
    public async Task HandleSyncContacts_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IContactRelationshipService svc = Substitute.For<IContactRelationshipService>();
        ChatContactHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, bool allow, int friends, int incoming, int outgoing, int invitations) = await RunAsync<SyncContacts, SyncContactsReply, (OpStatus, bool, int, int, int, int)>(
            static _ => { }, handlers.HandleSyncContactsAsync,
            x => (x.Status, x.AllowStrangerMessages, x.Friends.Length, x.IncomingRequests.Length, x.OutgoingRequests.Length, x.RoomInvitations.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.True(allow);
        Assert.Equal(0, friends + incoming + outgoing + invitations);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleSendFriendRequest_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IContactRelationshipService svc = Substitute.For<IContactRelationshipService>();
        ChatContactHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid requestId, bool auto) = await RunAsync<SendFriendRequest, SendFriendRequestReply, (OpStatus, Guid, bool)>(
            p => { p.TargetMemberId = Guid.CreateVersion7(); p.Greeting = "hi"; }, handlers.HandleSendFriendRequestAsync,
            x => (x.Status, x.RequestId, x.AutoAccepted));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, requestId);
        Assert.False(auto);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleSendMessage_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomMessagingService messaging = Substitute.For<IRoomMessagingService>();
        IRoomSyncService sync = Substitute.For<IRoomSyncService>();
        ChatHandlers handlers = new(messaging, sync, NewRegistry());
        Guid roomId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();

        (OpStatus status, Guid room, Guid client, Guid msg, long seq, long at) = await RunAsync<SendMessage, SendMessageReply, (OpStatus, Guid, Guid, Guid, long, long)>(
            p => { p.RoomId = roomId; p.ClientMessageId = clientId; p.Body = "hello"; }, handlers.HandleSendMessageAsync,
            x => (x.Status, x.RoomId, x.ClientMessageId, x.MessageId, x.RoomSeq, x.CreatedAtUnixMs));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.Equal(clientId, client);
        Assert.Equal(Guid.Empty, msg);
        Assert.Equal(0L, seq);
        Assert.Equal(0L, at);
        AssertNoServiceCalls(messaging, sync);
    }

    [Fact]
    public async Task HandleSyncRooms_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomMessagingService messaging = Substitute.For<IRoomMessagingService>();
        IRoomSyncService sync = Substitute.For<IRoomSyncService>();
        ChatHandlers handlers = new(messaging, sync, NewRegistry());

        (OpStatus status, int rooms) = await RunAsync<SyncRooms, SyncRoomsReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleSyncRoomsAsync, x => (x.Status, x.Rooms.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, rooms);
        AssertNoServiceCalls(messaging, sync);
    }

    [Fact]
    public async Task HandleSyncRoom_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomMessagingService messaging = Substitute.For<IRoomMessagingService>();
        IRoomSyncService sync = Substitute.For<IRoomSyncService>();
        ChatHandlers handlers = new(messaging, sync, NewRegistry());
        Guid roomId = Guid.CreateVersion7();

        (OpStatus status, Guid room, bool more, int messages) = await RunAsync<SyncRoom, SyncRoomReply, (OpStatus, Guid, bool, int)>(
            p => { p.RoomId = roomId; p.SinceModSeq = 5; p.Limit = 10; }, handlers.HandleSyncRoomAsync,
            x => (x.Status, x.RoomId, x.HasMore, x.Messages.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.False(more);
        Assert.Equal(0, messages);
        AssertNoServiceCalls(messaging, sync);
    }

    [Fact]
    public async Task HandleGetRoomHistory_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomMessagingService messaging = Substitute.For<IRoomMessagingService>();
        IRoomSyncService sync = Substitute.For<IRoomSyncService>();
        ChatHandlers handlers = new(messaging, sync, NewRegistry());
        Guid roomId = Guid.CreateVersion7();

        (OpStatus status, Guid room, bool more, int messages) = await RunAsync<GetRoomHistory, GetRoomHistoryReply, (OpStatus, Guid, bool, int)>(
            p => { p.RoomId = roomId; p.BeforeRoomSeq = 9; p.Limit = 10; }, handlers.HandleGetRoomHistoryAsync,
            x => (x.Status, x.RoomId, x.HasMore, x.Messages.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.False(more);
        Assert.Equal(0, messages);
        AssertNoServiceCalls(messaging, sync);
    }

    [Fact]
    public async Task HandleSyncConversationLabels_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IConversationLabelService svc = Substitute.For<IConversationLabelService>();
        ChatLabelHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int labels) = await RunAsync<SyncConversationLabels, SyncConversationLabelsReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleSyncConversationLabelsAsync, x => (x.Status, x.Labels.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, labels);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleUpsertConversationLabel_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IConversationLabelService svc = Substitute.For<IConversationLabelService>();
        ChatLabelHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid id, string name, int rooms) = await RunAsync<UpsertConversationLabel, UpsertConversationLabelReply, (OpStatus, Guid, string, int)>(
            p => { p.LabelId = Guid.CreateVersion7(); p.Name = "x"; }, handlers.HandleUpsertConversationLabelAsync,
            x => (x.Status, x.Label.LabelId, x.Label.Name, x.Label.RoomIds.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, id);
        Assert.Equal(string.Empty, name);
        Assert.Equal(0, rooms);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListRoomMembers_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomModerationService moderation = Substitute.For<IRoomModerationService>();
        ChatModerationHandlers handlers = new(moderation, NewRegistry());
        Guid roomId = Guid.CreateVersion7();

        (OpStatus status, Guid room, int members) = await RunAsync<ListRoomMembers, ListRoomMembersReply, (OpStatus, Guid, int)>(
            p => { p.RoomId = roomId; }, handlers.HandleListRoomMembersAsync, x => (x.Status, x.RoomId, x.Members.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.Equal(0, members);
        AssertNoServiceCalls(moderation);
    }

    [Fact]
    public async Task HandleSearchRoomMessages_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomPreferenceService preferences = Substitute.For<IRoomPreferenceService>();
        ChatPreferenceHandlers handlers = new(preferences, NewRegistry());
        Guid roomId = Guid.CreateVersion7();

        (OpStatus status, Guid room, int messages) = await RunAsync<SearchRoomMessages, SearchRoomMessagesReply, (OpStatus, Guid, int)>(
            p => { p.RoomId = roomId; p.Query = "q"; }, handlers.HandleSearchRoomMessagesAsync, x => (x.Status, x.RoomId, x.Messages.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.Equal(0, messages);
        AssertNoServiceCalls(preferences);
    }

    [Fact]
    public async Task HandleListMutualGroups_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomPreferenceService preferences = Substitute.For<IRoomPreferenceService>();
        ChatPreferenceHandlers handlers = new(preferences, NewRegistry());
        Guid peerId = Guid.CreateVersion7();

        (OpStatus status, Guid peer, int rooms) = await RunAsync<ListMutualGroups, ListMutualGroupsReply, (OpStatus, Guid, int)>(
            p => { p.PeerMemberId = peerId; }, handlers.HandleListMutualGroupsAsync, x => (x.Status, x.PeerMemberId, x.Rooms.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(peerId, peer);
        Assert.Equal(0, rooms);
        AssertNoServiceCalls(preferences);
    }

    [Fact]
    public async Task HandleListPublicChannels_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomCreationService creation = Substitute.For<IRoomCreationService>();
        IRoomMembershipService membership = Substitute.For<IRoomMembershipService>();
        ChatRoomHandlers handlers = new(creation, membership, NewRegistry());

        (OpStatus status, int channels, bool more) = await RunAsync<ListPublicChannels, ListPublicChannelsReply, (OpStatus, int, bool)>(
            p => { p.Query = "a"; p.Limit = 10; }, handlers.HandleListPublicChannelsAsync, x => (x.Status, x.Channels.Length, x.HasMore));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, channels);
        Assert.False(more);
        AssertNoServiceCalls(membership);
    }

    [Fact]
    public async Task HandleListRoomBoardItems_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomBoardService board = Substitute.For<IRoomBoardService>();
        ChatBoardHandlers handlers = new(board, NewRegistry());
        Guid roomId = Guid.CreateVersion7();

        (OpStatus status, Guid room, int items) = await RunAsync<ListRoomBoardItems, ListRoomBoardItemsReply, (OpStatus, Guid, int)>(
            p => { p.RoomId = roomId; }, handlers.HandleListRoomBoardItemsAsync, x => (x.Status, x.RoomId, x.Items.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.Equal(0, items);
        AssertNoServiceCalls(board);
    }

    [Fact]
    public async Task HandleUpsertRoomBoardItem_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomBoardService board = Substitute.For<IRoomBoardService>();
        ChatBoardHandlers handlers = new(board, NewRegistry());

        (OpStatus status, Guid itemId, string title) = await RunAsync<UpsertRoomBoardItem, UpsertRoomBoardItemReply, (OpStatus, Guid, string)>(
            p => { p.ItemId = Guid.CreateVersion7(); p.RoomId = Guid.CreateVersion7(); p.Title = "t"; }, handlers.HandleUpsertRoomBoardItemAsync,
            x => (x.Status, x.Item.ItemId, x.Item.Title));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, itemId);
        Assert.Equal(string.Empty, title);
        AssertNoServiceCalls(board);
    }

    [Fact]
    public async Task HandleListOverseeRooms_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomOverseeService svc = Substitute.For<IRoomOverseeService>();
        ChatOverseeHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, bool more, int rooms) = await RunAsync<ListOverseeRooms, ListOverseeRoomsReply, (OpStatus, bool, int)>(
            p => { p.Limit = 5; }, handlers.HandleListOverseeRoomsAsync, x => (x.Status, x.HasMore, x.Rooms.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.False(more);
        Assert.Equal(0, rooms);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleReadOverseeRoomHistory_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomOverseeService svc = Substitute.For<IRoomOverseeService>();
        ChatOverseeHandlers handlers = new(svc, NewRegistry());
        Guid roomId = Guid.CreateVersion7();

        (OpStatus status, Guid room, bool more, int messages) = await RunAsync<ReadOverseeRoomHistory, ReadOverseeRoomHistoryReply, (OpStatus, Guid, bool, int)>(
            p => { p.RoomId = roomId; p.Limit = 5; }, handlers.HandleReadOverseeRoomHistoryAsync,
            x => (x.Status, x.RoomId, x.HasMore, x.Messages.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.False(more);
        Assert.Equal(0, messages);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleGetRoomReadStates_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomPresenceService svc = Substitute.For<IRoomPresenceService>();
        ChatPresenceHandlers handlers = new(svc, NewRegistry());
        Guid roomId = Guid.CreateVersion7();

        (OpStatus status, Guid room, bool receipts, bool aggregate, int members, int seqs) =
            await RunAsync<GetRoomReadStates, GetRoomReadStatesReply, (OpStatus, Guid, bool, bool, int, int)>(
                p => { p.RoomId = roomId; }, handlers.HandleGetRoomReadStatesAsync,
                x => (x.Status, x.RoomId, x.ReceiptsEnabled, x.IsAggregate, x.MemberIds.Length, x.ReadSeqs.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(roomId, room);
        Assert.False(receipts);
        Assert.False(aggregate);
        Assert.Equal(0, members + seqs);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleOpenDirectRoom_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomCreationService creation = Substitute.For<IRoomCreationService>();
        IRoomMembershipService membership = Substitute.For<IRoomMembershipService>();
        ChatRoomHandlers handlers = new(creation, membership, NewRegistry());

        (OpStatus status, Guid room, RoomKind kind, long seq) = await RunAsync<OpenDirectRoom, OpenRoomReply, (OpStatus, Guid, RoomKind, long)>(
            p => { p.PeerMemberId = Guid.CreateVersion7(); }, handlers.HandleOpenDirectRoomAsync,
            x => (x.Status, x.RoomId, x.Kind, x.LastSeq));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, room);
        Assert.Equal(RoomKind.Direct, kind);
        Assert.Equal(0L, seq);
        AssertNoServiceCalls(creation, membership);
    }

    [Fact]
    public async Task HandleCreateChannel_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IRoomCreationService creation = Substitute.For<IRoomCreationService>();
        IRoomMembershipService membership = Substitute.For<IRoomMembershipService>();
        ChatRoomHandlers handlers = new(creation, membership, NewRegistry());

        (OpStatus status, Guid room, RoomKind kind, long seq) = await RunAsync<CreateChannel, OpenRoomReply, (OpStatus, Guid, RoomKind, long)>(
            p => { p.Name = "general"; }, handlers.HandleCreateChannelAsync,
            x => (x.Status, x.RoomId, x.Kind, x.LastSeq));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, room);
        Assert.Equal(RoomKind.Direct, kind);
        Assert.Equal(0L, seq);
        AssertNoServiceCalls(creation, membership);
    }
}
