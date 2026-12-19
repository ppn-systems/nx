// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Session;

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
            _ = h.Socket.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationsOutcome(OpStatus.Forbidden, []));
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            _ = await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            _ = await h.Socket.Received(1).SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await h.Socket.DidNotReceive().SyncConversationAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadRooms_Reload_KeepsKnownCustomerHandle()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            h.PushChannelContact(new ChannelContactSnapshot(ChannelSnapshots.Contact, "Lan", "Lan", "0901234567", Guid.Empty, [], 0));

            IReadOnlyList<ConversationRoomItem> reloaded = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            ConversationRoomItem room = Assert.Single(reloaded, r => r.Section == WorkspaceSection.Omnichannel);
            Assert.Equal("0901234567", room.CustomerHandle);
        }
    }

    [Fact]
    public async Task LoadRooms_SyncFails_RoutesCachedOmnichannelRoomsToTheOmnichannelPath()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        SessionHarness first = new(s_read, store: store);
        await using (first.ConfigureAwait(true))
        {
            await first.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
        }

        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Unavailable, []));
            IReadOnlyList<ConversationRoomItem> rooms = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            _ = Assert.Single(rooms, r => r.RoomId == s_room);

            _ = await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            _ = await h.Socket.Received(1).SyncConversationAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await h.Socket.DidNotReceive().SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadRooms_ConversationSyncThrows_RoutesCachedOmnichannelRoomsToTheOmnichannelPath()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        SessionHarness first = new(s_read, store: store);
        await using (first.ConfigureAwait(true))
        {
            await first.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
        }

        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
            _ = h.Socket.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns<SyncConversationsOutcome>(_ => throw new InvalidOperationException("down"));
            IReadOnlyList<ConversationRoomItem> rooms = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            _ = Assert.Single(rooms, r => r.RoomId == s_room);

            _ = await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

            _ = await h.Socket.Received(1).SyncConversationAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetOmnichannelState_Ok_WritesTheUpdatedRoomToTheLocalStoreOnce()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            _ = h.Socket.SetConversationStateAsync(s_room, ConversationState.Resolved, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            OpStatus status = await h.Session.SetOmnichannelStateAsync(s_room, ConversationState.Resolved).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(1, h.Log.Count(e => e == "UpsertRoom"));
        }
    }

    [Fact]
    public async Task SetOmnichannelState_NotOk_WritesNothing()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            _ = h.Socket.SetConversationStateAsync(s_room, ConversationState.Resolved, Arg.Any<CancellationToken>()).Returns(OpStatus.Forbidden);

            OpStatus status = await h.Session.SetOmnichannelStateAsync(s_room, ConversationState.Resolved).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
            Assert.DoesNotContain("UpsertRoom", h.Log);
        }
    }

    [Fact]
    public async Task UpdateRoom_StoreThrows_IsSwallowedAndMemoryStillUpdated()
    {
        LoggedWorkspaceStore store = new() { ThrowOnUpsertRoom = true };
        SessionHarness h = new(s_readHandle, store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            _ = h.Socket.UpdateChannelContactAsync(ChannelSnapshots.Contact, "Lan", "0901", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            OpStatus status = await h.Session.UpdateOmnichannelCustomerInfoAsync(s_room, "Lan", "0901").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Contains("UpsertRoom", h.Log);

            // The in-memory room carries the new handle although the write-through failed: a later push keeps it.
            ConversationRoomItem? seen = null;
            h.Session.OmnichannelConversationChanged += r => seen = r;
            h.PushConversation(ChannelSnapshots.Conv(s_room));
            Assert.NotNull(seen);
            Assert.Equal("0901", seen.CustomerHandle);
        }
    }

    [Fact]
    public async Task UpdateRoom_UnknownRoom_NoStoreWrite()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.SetConversationStateAsync(s_room, ConversationState.Resolved, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            OpStatus status = await h.Session.SetOmnichannelStateAsync(s_room, ConversationState.Resolved).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.DoesNotContain("UpsertRoom", h.Log);
        }
    }

    [Fact]
    public async Task ConversationPush_RaisesConversationChangedBeforeLabelsChanged_AndLabelsOnlyWhenTagsChanged()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            h.Session.OmnichannelConversationChanged += _ => h.Mark("Conversation");
            h.Session.OmnichannelLabelsChanged += _ => h.Mark("Labels");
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
    public async Task MessagePush_UnknownRoom_IsIgnored_KnownRoom_UsesCachedNames()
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

            ChatMessageItem item = Assert.Single(received);
            Assert.Equal("Lan", item.SenderName);
            Assert.Equal(2, item.RoomSeq);
        }
    }

    [Fact]
    public async Task Dispose_KeepsPersistedChannelRoomsInTheWorkspaceDb()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-room-" + Guid.NewGuid().ToString("N"), "workspace.db");
        try
        {
            SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", path).ConfigureAwait(true);
            SessionHarness h = new(s_read, store: store);
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            _ = h.Socket.SetConversationStateAsync(s_room, ConversationState.Resolved, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = await h.Session.SetOmnichannelStateAsync(s_room, ConversationState.Resolved).ConfigureAwait(true);
            await h.DisposeAsync().ConfigureAwait(true);

            Assert.True(File.Exists(path));
            SqliteLocalWorkspaceStore reopened = await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", path).ConfigureAwait(true);
            await using (reopened.ConfigureAwait(true))
            {
                ConversationRoomItem room = Assert.Single(await reopened.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_room);
                Assert.Equal(ConversationState.Resolved, room.ChannelState);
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
