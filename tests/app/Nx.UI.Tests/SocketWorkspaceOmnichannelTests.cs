// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Shell.Services;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; real sessions are disposed via await using.")]
public sealed class SocketWorkspaceOmnichannelTests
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
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(3, rooms.Count);
            ConversationRoomItem omni = Assert.Single(rooms, r => r.Section == WorkspaceSection.Omnichannel);
            Assert.Equal(ConversationKind.ExternalCustomer, omni.Kind);
            Assert.Equal(ExternalChannelKind.ZaloPersonal, omni.ExternalChannel);
            Assert.Equal(ConversationState.Open, omni.OmniState);
            Assert.Equal(s_contact, omni.OmniContactId);
            Assert.Equal(3, (await store.LoadRoomsAsync().ConfigureAwait(true)).Count);
        }
    }

    [Fact]
    public async Task LoadRooms_OmnichannelForbidden_ReturnsChatRoomsOnly()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        _ = socket.SyncOmniConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncOmniConversationsOutcome(OpStatus.Forbidden, []));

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
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);

            _ = socket.SyncOmniConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncOmniConversationsOutcome(OpStatus.Unavailable, []));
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
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.SyncOmniConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncOmniConversationOutcome(OpStatus.Ok, s_omni, 3, true, [Msg(1, MessageDirection.Inbound), Msg(2, MessageDirection.Inbound)]));
        _ = socket.SyncOmniConversationAsync(s_omni, 2, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncOmniConversationOutcome(OpStatus.Ok, s_omni, 3, false, [Msg(3, MessageDirection.Inbound)]));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> messages = await session.LoadMessagesAsync(s_omni).ConfigureAwait(true);

            Assert.Equal(3, messages.Count);
            _ = await socket.Received(1).SyncOmniConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.Received(1).SyncOmniConversationAsync(s_omni, 2, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MapMessage_InboundOutboundNote_SetsSenderAndNoteFlags()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.SyncOmniConversationAsync(s_omni, 0, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncOmniConversationOutcome(
                OpStatus.Ok,
                s_omni,
                3,
                false,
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
    public async Task SendMessage_OmnichannelNote_CallsAddOmniInternalNote()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        Guid clientId = Guid.NewGuid();
        _ = socket.AddOmniInternalNoteAsync(s_omni, clientId, "note", Arg.Any<CancellationToken>())
            .Returns(new SendOmniMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 4, 1_700_000_000_000));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            ChatMessageItem sent = await session.SendMessageAsync(s_omni, clientId, "note", null, true, []).ConfigureAwait(true);

            Assert.True(sent.IsInternalNote);
            Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
            _ = await socket.Received(1).AddOmniInternalNoteAsync(s_omni, clientId, "note", Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default!, default, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendMessage_OmnichannelReply_CallsSendOmniReply()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        Guid clientId = Guid.NewGuid();
        _ = socket.SendOmniReplyAsync(s_omni, clientId, "hi", Arg.Any<CancellationToken>())
            .Returns(new SendOmniMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 4, 1_700_000_000_000));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            ChatMessageItem sent = await session.SendMessageAsync(s_omni, clientId, "hi", null, false, []).ConfigureAwait(true);

            Assert.False(sent.IsInternalNote);
            _ = await socket.Received(1).SendOmniReplyAsync(s_omni, clientId, "hi", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendMessage_ChatRoomNote_StillThrowsNotSupported()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<NotSupportedException>(
                () => session.SendMessageAsync(s_chatA, Guid.NewGuid(), "x", null, true, [])).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MarkRead_OmnichannelRoom_CallsMarkOmniConversationRead()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.MarkOmniConversationReadAsync(s_omni, 3, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);

        SocketWorkspaceSession session = CreateSession(socket, store);
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            await session.MarkReadAsync(s_omni, 3).ConfigureAwait(true);

            _ = await socket.Received(1).MarkOmniConversationReadAsync(s_omni, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await socket.DidNotReceiveWithAnyArgs().MarkRoomReadAsync(default, default, default).ConfigureAwait(true);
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
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));
        _ = socket.SetOmniConversationAssigneesAsync(s_omni, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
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

    [Fact]
    public async Task ConversationChangedPush_ExistingRoom_KeepsLocalReadState()
    {
        ISocketSession socket = CreateSocket(out _, out Action<OmniConversationSnapshot> pushConv);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 6, lastReadSeq: 5, unread: 1));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem? raised = null;
            session.OmnichannelConversationChanged += r => raised = r;

            pushConv(Conv(s_omni, lastSeq: 8, lastReadSeq: 0, unread: 0));

            Assert.NotNull(raised);
            Assert.Equal(5, raised.LastReadSeq);
            Assert.Equal(3, raised.UnreadCount);
        }
    }

    [Fact]
    public async Task ConversationChangedPush_NewRoom_RaisesOmnichannelConversationChanged()
    {
        ISocketSession socket = CreateSocket(out _, out Action<OmniConversationSnapshot> pushConv);
        ArrangeChatRooms(socket);

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            ConversationRoomItem? raised = null;
            session.OmnichannelConversationChanged += r => raised = r;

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
        ISocketSession socket = CreateSocket(out Action<OmniMessageSnapshot> pushMsg, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, lastSeq: 3));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ChatMessageItem> received = [];
            session.MessageReceived += received.Add;

            pushMsg(Msg(4, MessageDirection.Inbound));
            pushMsg(new OmniMessageSnapshot(
                Guid.NewGuid(), Guid.NewGuid(), 1, MessageDirection.Inbound, Guid.Empty, Guid.Empty, "unknown", Guid.Empty,
                string.Empty, string.Empty, 0, DeliveryState.None, 1_700_000_000_000, Guid.Empty, false, Reaction.None, Reaction.None));

            ChatMessageItem item = Assert.Single(received);
            Assert.Equal(s_omni, item.RoomId);
            Assert.Equal(4, item.RoomSeq);
        }
    }

    [Fact]
    public async Task PermissionsChanged_UpdatesSetAndRaisesEvent()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<string[]>? permissionsPush = null;
        _ = socket.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(cb => permissionsPush = cb)).Returns(Substitute.For<IDisposable>());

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
    public async Task ConversationChangedWithTagIds_MakesLoadLabelsReturnTagWithRoomId()
    {
        Guid tag = Guid.Parse("01930000-0000-7000-8000-00000000d777");
        ISocketSession socket = CreateSocket(out _, out Action<OmniConversationSnapshot> pushConversation);
        _ = socket.ListOmniTagsAsync(false, Arg.Any<CancellationToken>())
            .Returns(new ListOmniTagsOutcome(OpStatus.Ok, [new OmniTagSnapshot(tag, "VIP", 0xFFE53935, 0, false)]));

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
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA), Conv(s_omniB, 3, account: s_accountB));
        ArrangeAccounts(socket, false, Account(s_accountA, "A", ChannelAccountState.NeedsRelogin), Account(s_accountB, "B", ChannelAccountState.Active));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);

            ConversationRoomItem blocked = Assert.Single(rooms, r => r.RoomId == s_omni);
            ConversationRoomItem open = Assert.Single(rooms, r => r.RoomId == s_omniB);
            Assert.True(blocked.IsExternalSendUnavailable);
            Assert.Equal(s_accountA, blocked.OmniChannelAccountId);
            Assert.False(open.IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task LoadRooms_AccountListFails_RoomsStillLoad_AndAreSendAvailable()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
        _ = socket.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns<ListChannelAccountsOutcome>(_ => throw new InvalidOperationException("down"));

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
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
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
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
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
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
        Guid clientId = Guid.NewGuid();
        _ = socket.SendOmniReplyAsync(s_omni, clientId, "hi", Arg.Any<CancellationToken>())
            .Returns(new SendOmniMessageOutcome(OpStatus.Unavailable, Guid.Empty, 0, 0));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ConversationRoomItem> changed = [];
            session.OmnichannelConversationChanged += changed.Add;

            ChatMessageItem sent = await session.SendMessageAsync(s_omni, clientId, "hi", null, false, []).ConfigureAwait(true);

            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            Assert.True(Assert.Single(changed).IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task AddInternalNote_WhileSendUnavailable_IsSentAndStaysOk()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
        ArrangeAccounts(socket, false, Account(s_accountA, "A", ChannelAccountState.NeedsRelogin));
        Guid clientId = Guid.NewGuid();
        _ = socket.AddOmniInternalNoteAsync(s_omni, clientId, "note", Arg.Any<CancellationToken>())
            .Returns(new SendOmniMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 4, 1_700_000_000_000));

        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);

            ChatMessageItem note = await session.SendMessageAsync(s_omni, clientId, "note", null, true, []).ConfigureAwait(true);

            Assert.Equal(MessageDeliveryState.Sent, note.DeliveryState);
            _ = await socket.DidNotReceiveWithAnyArgs().SendOmniReplyAsync(default, default, default!, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Notices_CallerCannotManage_AreAlwaysEmpty()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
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
    public async Task Notices_CallerCanManage_ListZaloAccountsInNeedsRelogin()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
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
            Assert.Equal(["Alpha", "Beta"], [.. notices.Select(n => n.DisplayName)]);
            Assert.NotEmpty(raised);

            push(Account(s_accountB, "Beta", ChannelAccountState.Active));
            Assert.Equal("Alpha", Assert.Single(await session.LoadChannelAccountNoticesAsync().ConfigureAwait(true)).DisplayName);
        }
    }

    [Fact]
    public async Task NoReasonReachesUiModels()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeChatRooms(socket);
        ArrangeOmniRooms(socket, Conv(s_omni, 3, account: s_accountA));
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

    private static ChannelAccountSnapshot Account(Guid id, string name, ChannelAccountState state)
        => new(id, ChannelKind.ZaloPersonal, name, state, string.Empty, 0);

    private static void ArrangeAccounts(ISocketSession socket, bool canManage, params ChannelAccountSnapshot[] accounts)
        => _ = socket.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(new ListChannelAccountsOutcome(OpStatus.Ok, accounts, canManage));

    private static Action<ChannelAccountSnapshot> CaptureAccountPush(ISocketSession socket)
    {
        Action<ChannelAccountSnapshot>? callback = null;
        _ = socket.SubscribeChannelAccountStatusChanges(Arg.Do<Action<ChannelAccountSnapshot>>(cb => callback = cb)).Returns(Substitute.For<IDisposable>());
        return account => callback!(account);
    }

    private static void ArrangeChatRooms(ISocketSession socket)
        => _ = socket.SyncRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(new SyncRoomsOutcome(OpStatus.Ok, [ChatRoom(s_chatA), ChatRoom(s_chatB)]));

    private static void ArrangeOmniRooms(ISocketSession socket, params OmniConversationSnapshot[] conversations)
        => _ = socket.SyncOmniConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncOmniConversationsOutcome(OpStatus.Ok, conversations));

    private static ChatRoomSummarySnapshot ChatRoom(Guid id)
        => new(id, RoomKind.PublicChannel, "Chat", string.Empty, Guid.Empty, 5, 1, 1, RoomMemberRole.Member, 5, 0, 0, 0);

    private static OmniConversationSnapshot Conv(Guid id, long lastSeq, long lastReadSeq = 0, int unread = 0, Guid? account = null)
        => new(
            id,
            account ?? Guid.NewGuid(),
            ChannelKind.ZaloPersonal,
            s_contact,
            "Khách",
            Guid.Empty,
            ConversationState.Open,
            lastSeq,
            lastReadSeq,
            unread,
            1_700_000_000_000,
            "preview",
            [],
            0,
            [],
            false,
            0,
            0);

    private static OmniMessageSnapshot Msg(long seq, MessageDirection direction, Guid sender = default)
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
                OrganizationName = "Org",
                OrganizationSlug = "org",
                MemberId = s_me,
                DisplayName = "Tôi",
                EffectivePermissions = new HashSet<string>(permissions),
            },
            socket,
            localStore: store);

    private static ISocketSession CreateSocket(out Action<OmniMessageSnapshot> messagePush, out Action<OmniConversationSnapshot> conversationPush)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<OmniMessageSnapshot>? msgCb = null;
        Action<OmniConversationSnapshot>? convCb = null;
        _ = socket.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.SubscribeOmniMessages(Arg.Do<Action<OmniMessageSnapshot>>(cb => msgCb = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.SubscribeOmniConversationChanges(Arg.Do<Action<OmniConversationSnapshot>>(cb => convCb = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<Nx.Socket.Identity.OrganizationMemberSnapshot>)[]));
        messagePush = m => msgCb!(m);
        conversationPush = c => convCb!(c);
        return socket;
    }
}
