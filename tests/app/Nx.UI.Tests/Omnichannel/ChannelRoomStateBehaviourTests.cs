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
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>
/// Pins everything the in-memory omnichannel room dictionary does for the <c>SocketWorkspaceSession</c> facade:
/// routing, reload, write-through and the event order of the conversation push.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class ChannelRoomStateBehaviourTests
{
    private static readonly string[] s_read = [OmnichannelPermissions.Read];
    private static readonly string[] s_readHandle = [OmnichannelPermissions.Read, OmnichannelPermissions.Handle];
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_tag = Guid.Parse("01930000-0000-7000-8000-00000000a0e1");

    [Fact]
    public async Task LoadRooms_OmnichannelForbidden_ClearsRooms_SoLoadMessagesRoutesToTheChatSync()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationsOutcome(OpStatus.Forbidden, []));
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            _ = await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            _ = await h.Socket.Messages.Received(1).SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await h.Socket.ChannelMessages.DidNotReceive().SyncConversationAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadRooms_Reload_KeepsKnownCustomerHandle()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            h.PushChannelContact(new ChannelContactSnapshot(ChannelSnapshots.Contact, "Lan", "0901234567"));

            IReadOnlyList<ConversationRoomItem> reloaded = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            ConversationRoomItem room = Assert.Single(reloaded, r => r.Section == WorkspaceSection.Omnichannel);
            Assert.Equal("0901234567", room.CustomerHandle);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadRooms_SyncFailsOrThrows_RoutesCachedOmnichannelRoomsToTheOmnichannelPath(bool conversationSyncThrows)
    {
        LoggedWorkspaceStore store = new() { OutlivesSessions = true };
        SessionHarness first = new(s_read, store: store);
        await using (first.ConfigureAwait(true))
        {
            await first.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
        }

        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
                .Returns(new SyncRoomsOutcome(conversationSyncThrows ? OpStatus.Ok : OpStatus.Unavailable, []));
            if (conversationSyncThrows)
            {
                _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                    .Returns<SyncConversationsOutcome>(_ => throw new InvalidOperationException("down"));
            }

            IReadOnlyList<ConversationRoomItem> rooms = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            _ = Assert.Single(rooms, r => r.RoomId == s_room);

            _ = await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            _ = await h.Socket.ChannelMessages.Received(1).SyncConversationAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await h.Socket.Messages.DidNotReceive().SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConversationPush_RaisesConversationChangedBeforeLabelsChanged_AndLabelsOnlyWhenTagsChanged()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            h.Session.CustomerConversations.OmnichannelConversationChanged += _ => h.Mark("Conversation");
            h.Session.Tags.LabelsChanged += _ => h.Mark("Labels");
            ConversationSnapshot push = ChannelSnapshots.Conv(s_room, tags: [s_tag]);

            h.PushConversation(push);
            string[] first = [.. h.Log.Where(e => !e.StartsWith("Subscribe", StringComparison.Ordinal))];
            h.PushConversation(push);
            string[] all = [.. h.Log.Where(e => !e.StartsWith("Subscribe", StringComparison.Ordinal))];

            Assert.Equal(["UpsertRoom", "Conversation", "Labels"], first);
            Assert.Equal(["UpsertRoom", "Conversation", "Labels", "UpsertRoom", "Conversation"], all);
        }
    }

    [Fact]
    public async Task MessagePush_UnknownRoom_WaitsForIt_KnownRoom_UsesCachedNames()
    {
        SessionHarness h = new(s_read) { Directory = [new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "lan@example.test")] };
        await using (h.ConfigureAwait(true))
        {
            List<ChatMessageItem> received = [];
            h.Session.MessageReceived += received.Add;

            h.PushChannelMessage(ChannelSnapshots.Msg(s_room, 1, SessionHarness.Other, MessageDirection.Outbound));
            Assert.Empty(received);

            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            h.PushChannelMessage(ChannelSnapshots.Msg(s_room, 2, SessionHarness.Other, MessageDirection.Outbound));

            Assert.Equal([1L, 2L], received.Select(static m => m.RoomSeq));
            Assert.Equal("Lan", received[^1].SenderName);
        }
    }

    [Fact]
    public async Task Dispose_KeepsPersistedChannelRoomsInTheWorkspaceDb()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-room-" + Guid.NewGuid().ToString("N"), "store-1");
        try
        {
            LocalWorkspaceStore store = await LocalWorkspaceStore.OpenOnDiskAsync("0123456789abcdef", path).ConfigureAwait(true);
            SessionHarness h = new(s_readHandle, store: store);
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            _ = h.Socket.ChannelContacts.UpdateChannelContactAsync(ChannelSnapshots.Contact, "Lan", "0901", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = await h.Session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(s_room, "Lan", "0901").ConfigureAwait(true);
            await h.DisposeAsync().ConfigureAwait(true);

            Assert.True(Directory.Exists(path));
            LocalWorkspaceStore reopened = await LocalWorkspaceStore.OpenOnDiskAsync("0123456789abcdef", path).ConfigureAwait(true);
            await using (reopened.ConfigureAwait(true))
            {
                ConversationRoomItem room = Assert.Single(await reopened.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_room);
                Assert.Equal(string.Empty, room.CustomerHandle); // No store holds a phone number.
            }
        }
        finally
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
    }
}
