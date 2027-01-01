// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Services.Rooms;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Rooms;

public sealed class RoomCacheEvictionTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000e002");

    private static ChatRoomListPush Push(RoomListChangeKind kind, Guid? room = null) => new(room ?? s_room, kind, 5, 2);

    private static async Task SeedAsync(DiskLocalWorkspaceStore store, Guid roomId)
    {
        await store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "kenh",
            LastActivityAtUtc = s_now,
        }).ConfigureAwait(true);
        await store.UpsertMessagesAsync(roomId, [new StoredMessage(
            new ChatMessageItem
            {
                MessageId = Guid.NewGuid(),
                RoomId = roomId,
                RoomSeq = 1,
                SenderId = Guid.NewGuid(),
                SenderName = "An",
                Body = "hi",
                CreatedAtUtc = s_now,
            },
            1)]).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(RoomListChangeKind.Left)]
    [InlineData(RoomListChangeKind.RoomDeleted)]
    public async Task OnPush_LeftOrRoomDeleted_ForwardsThenRemovesRoomFromLocalStore(RoomListChangeKind kind)
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open(time: TimeProvider.System);
        await using ConfiguredAsyncDisposable guard = store.ConfigureAwait(true);
        await SeedAsync(store, s_room).ConfigureAwait(true);
        List<ChatRoomListPush> forwarded = [];

        new RoomCacheEviction(store, forwarded.Add).OnPush(Push(kind));

        _ = Assert.Single(forwarded);
        Assert.Empty(await store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Empty(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task OnPush_LeftForOtherRoom_KeepsUnrelatedRoom()
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open(time: TimeProvider.System);
        await using ConfiguredAsyncDisposable guard = store.ConfigureAwait(true);
        await SeedAsync(store, s_room).ConfigureAwait(true);
        await SeedAsync(store, s_other).ConfigureAwait(true);

        new RoomCacheEviction(store, static _ => { }).OnPush(Push(RoomListChangeKind.Left));

        ConversationRoomItem kept = Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Equal(s_other, kept.RoomId);
        _ = Assert.Single(await store.LoadMessagesAsync(s_other, 10).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(RoomListChangeKind.ReadStateUpdated)]
    [InlineData(RoomListChangeKind.MetadataUpdated)]
    [InlineData(RoomListChangeKind.Joined)]
    public async Task OnPush_OtherKinds_ForwardOnlyAndDoNotTouchLocalStore(RoomListChangeKind kind)
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open(time: TimeProvider.System);
        await using ConfiguredAsyncDisposable guard = store.ConfigureAwait(true);
        await SeedAsync(store, s_room).ConfigureAwait(true);
        List<ChatRoomListPush> forwarded = [];

        new RoomCacheEviction(store, forwarded.Add).OnPush(Push(kind));

        _ = Assert.Single(forwarded);
        _ = Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true));
        _ = Assert.Single(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
    }

    [Fact]
    public void OnPush_Left_StoreThrows_IsSwallowed()
    {
        ILocalWorkspaceStore store = Substitute.For<ILocalWorkspaceStore>();
        _ = store.RemoveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("disk")));

        Exception? ex = Record.Exception(() => new RoomCacheEviction(store, static _ => { }).OnPush(Push(RoomListChangeKind.Left)));

        Assert.Null(ex);
        _ = store.Received(1).RemoveRoomAsync(s_room, Arg.Any<CancellationToken>());
    }
}
