// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Threading;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
[SuppressMessage("Design", "CA1001", Justification = "DisposeAsync of IAsyncLifetime disposes the folder.")]
public sealed class LocalStoreWorkerTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly TempFolder _temp = new("nx-wk-");
    private readonly List<DiskLocalWorkspaceStore> _stores = [];

    private string DbPath => Path.Combine(_temp.Path, "scope", "store-1");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (DiskLocalWorkspaceStore store in this._stores)
        {
            await store.DisposeAsync().ConfigureAwait(true);
        }

        _temp.Dispose();
    }

    [Fact]
    public async Task Calls_FromSynchronizationContext_DoNotRunTheEngineOnThatContext()
    {
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        using SingleThreadContext context = new();
        using SemaphoreSlim release = new(0);
        ConversationRoomItem room = Room("ctx", s_t0);

        // The store's thread is held. Engine work run on the calling thread would finish inside the call; on the worker,
        // the call returns at once and the caller stays free.
        Task held = StoreProbe.QueuedAsync(store, () => Assert.True(release.Wait(TimeSpan.FromSeconds(30))));

        (bool doneWhileHeld, int before, int after, int count) = await context.RunAsync(async () =>
        {
            int beforeId = Environment.CurrentManagedThreadId;
            Task write = store.UpsertRoomAsync(room);
            bool done = write.IsCompleted;
            _ = release.Release();
            await write.ConfigureAwait(true);
            int afterId = Environment.CurrentManagedThreadId;
            IReadOnlyList<ConversationRoomItem> rooms = await store.LoadRoomsAsync().ConfigureAwait(true);
            return (done, beforeId, afterId, rooms.Count);
        }).ConfigureAwait(true);

        await held.ConfigureAwait(true);
        Assert.False(doneWhileHeld);
        Assert.Equal(context.ThreadId, before);
        Assert.Equal(context.ThreadId, after);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ConcurrentWrites_PreserveCallOrder()
    {
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        Guid roomId = Guid.NewGuid();
        Guid reusedId = Guid.NewGuid();
        List<Task> tasks = [];
        for (int i = 1; i <= 500; i++)
        {
            tasks.Add(store.SeedCursorAsync(roomId, i));
        }

        for (int i = 1; i <= 200; i++)
        {
            tasks.Add(store.UpsertMessagesAsync(roomId, [new StoredMessage(Message(roomId, i, "m" + i, Guid.NewGuid()), i)]));
        }

        tasks.Add(store.UpsertMessagesAsync(roomId, [new StoredMessage(Message(roomId, 201, "first", reusedId), 1000)]));
        tasks.Add(store.UpsertMessagesAsync(roomId, [new StoredMessage(Message(roomId, 201, "last", reusedId), 1001)]));
        await Task.WhenAll(tasks).ConfigureAwait(true);

        Assert.Equal(500, await store.GetHighestModSeqAsync(roomId).ConfigureAwait(true));
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(roomId, 1000).ConfigureAwait(true);
        Assert.Equal(201, loaded.Count);
        Assert.True(loaded.Select(m => m.RoomSeq).SequenceEqual(loaded.Select(m => m.RoomSeq).OrderBy(x => x)));
        Assert.Equal("last", loaded.Single(m => m.MessageId == reusedId).Body);
    }

    [Fact]
    public async Task Cancellation_BeforeStart_DoesNotTouchTheStore()
    {
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        ConversationRoomItem room = Room("cancelled", s_t0);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.UpsertRoomAsync(room, cts.Token)).ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.LoadRoomsAsync(cts.Token)).ConfigureAwait(true);

        IReadOnlyList<ConversationRoomItem> rooms = await store.LoadRoomsAsync().ConfigureAwait(true);
        Assert.DoesNotContain(rooms, r => r.RoomId == room.RoomId);
    }

    [Fact]
    public async Task Cancellation_WhileQueued_CompletesAsCancelledAndIsSkipped()
    {
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        List<Task> busy = [];
        for (int i = 0; i < 50; i++)
        {
            busy.Add(store.UpsertRoomAsync(Room("busy" + i, s_t0.AddMinutes(i))));
        }

        using CancellationTokenSource cts = new();
        ConversationRoomItem room = Room("queued-cancel", s_t0);
        Task queued = store.UpsertRoomAsync(room, cts.Token);
        await cts.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued).ConfigureAwait(true);
        await Task.WhenAll(busy).ConfigureAwait(true);

        IReadOnlyList<ConversationRoomItem> rooms = await store.LoadRoomsAsync().ConfigureAwait(true);
        Assert.DoesNotContain(rooms, r => r.RoomId == room.RoomId);
    }

    [Fact]
    public async Task DisposeAsync_DrainsQueuedWrites_ThenRejectsNewWork()
    {
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        List<Task> writes = [];
        for (int i = 0; i < 100; i++)
        {
            writes.Add(store.UpsertRoomAsync(Room("r" + i, s_t0.AddMinutes(i))));
        }

        await store.DisposeAsync().ConfigureAwait(true);
        await Task.WhenAll(writes).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.UpsertRoomAsync(Room("late", s_t0)).ConfigureAwait(true)).ConfigureAwait(true);

        DiskLocalWorkspaceStore reopened = await this.OpenAsync().ConfigureAwait(true);
        Assert.Equal(100, (await reopened.LoadRoomsAsync().ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task DisposeAsync_KeepsTheStoreOnDisk()
    {
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        await store.UpsertRoomAsync(Room("keep", s_t0)).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        Assert.True(Directory.Exists(this.DbPath));
    }

    private async Task<DiskLocalWorkspaceStore> OpenAsync()
    {
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        this._stores.Add(store);
        return store;
    }

    private static ConversationRoomItem Room(string title, DateTimeOffset lastActivity) => new()
    {
        RoomId = Guid.NewGuid(),
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = title,
        LastActivityAtUtc = lastActivity,
    };

    private static ChatMessageItem Message(Guid roomId, long seq, string body, Guid messageId) => new()
    {
        MessageId = messageId,
        RoomId = roomId,
        RoomSeq = seq,
        SenderId = Guid.NewGuid(),
        SenderName = "An",
        Body = body,
        CreatedAtUtc = s_t0,
    };
}
