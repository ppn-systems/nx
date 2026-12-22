// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
public sealed class LocalStoreWorkerTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-wk-" + Guid.NewGuid().ToString("N"));
    private readonly List<SqliteLocalWorkspaceStore> _stores = [];

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (SqliteLocalWorkspaceStore store in this._stores)
        {
            await store.DisposeAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(this._dir))
            {
                Directory.Delete(this._dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task Calls_FromSynchronizationContext_DoNotRunSqliteOnThatContext()
    {
        SqliteLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        using SingleThreadContext context = new();
        ConversationRoomItem room = Room("ctx", s_t0);

        // Another connection holds the write lock. SQLite run on the calling thread would sit inside the call until it
        // gave up; on the worker, the call returns at once and the caller stays free to release the lock.
        using SqliteConnection blocker = new($"Data Source={this.DbPath};Pooling=False");
        await blocker.OpenAsync().ConfigureAwait(true);

        (bool doneWhileLocked, int before, int after, int count) = await context.RunAsync(async () =>
        {
            int beforeId = Environment.CurrentManagedThreadId;
            using SqliteCommand command = blocker.CreateCommand();
            command.CommandText = "BEGIN IMMEDIATE";
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
            Task write = store.UpsertRoomAsync(room);
            bool done = write.IsCompleted;
            command.CommandText = "COMMIT";
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
            await write.ConfigureAwait(true);
            int afterId = Environment.CurrentManagedThreadId;
            IReadOnlyList<ConversationRoomItem> rooms = await store.LoadRoomsAsync().ConfigureAwait(true);
            return (done, beforeId, afterId, rooms.Count);
        }).ConfigureAwait(true);

        Assert.False(doneWhileLocked);
        Assert.Equal(context.ThreadId, before);
        Assert.Equal(context.ThreadId, after);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ConcurrentWrites_PreserveCallOrder()
    {
        SqliteLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        Guid roomId = Guid.NewGuid();
        Guid reusedId = Guid.NewGuid();
        List<Task> tasks = [];
        for (int i = 1; i <= 500; i++)
        {
            tasks.Add(store.SeedCursorAsync(roomId, i));
        }

        for (int i = 1; i <= 200; i++)
        {
            tasks.Add(store.UpsertMessagesAsync(roomId, [new StoredMessage(Message(roomId, i, "m" + i, Guid.NewGuid()), i, 0)]));
        }

        tasks.Add(store.UpsertMessagesAsync(roomId, [new StoredMessage(Message(roomId, 201, "first", reusedId), 1000, 0)]));
        tasks.Add(store.UpsertMessagesAsync(roomId, [new StoredMessage(Message(roomId, 201, "last", reusedId), 1001, 0)]));
        await Task.WhenAll(tasks).ConfigureAwait(true);

        Assert.Equal(500, await store.GetHighestModSeqAsync(roomId).ConfigureAwait(true));
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(roomId, 1000).ConfigureAwait(true);
        Assert.Equal(201, loaded.Count);
        Assert.True(loaded.Select(m => m.RoomSeq).SequenceEqual(loaded.Select(m => m.RoomSeq).OrderBy(x => x)));
        Assert.Equal("last", loaded.Single(m => m.MessageId == reusedId).Body);
    }

    [Fact]
    public async Task Cancellation_BeforeStart_DoesNotTouchSqlite()
    {
        SqliteLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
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
        SqliteLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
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
        SqliteLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        List<Task> writes = [];
        for (int i = 0; i < 100; i++)
        {
            writes.Add(store.UpsertRoomAsync(Room("r" + i, s_t0.AddMinutes(i))));
        }

        await store.DisposeAsync().ConfigureAwait(true);
        await Task.WhenAll(writes).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.UpsertRoomAsync(Room("late", s_t0)).ConfigureAwait(true)).ConfigureAwait(true);

        SqliteLocalWorkspaceStore reopened = await this.OpenAsync().ConfigureAwait(true);
        Assert.Equal(100, (await reopened.LoadRoomsAsync().ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task DisposeAsync_KeepsDatabaseFileOnDisk()
    {
        SqliteLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        await store.UpsertRoomAsync(Room("keep", s_t0)).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        Assert.True(File.Exists(this.DbPath));
    }

    private async Task<SqliteLocalWorkspaceStore> OpenAsync()
    {
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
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

    /// <summary>A dedicated thread that pumps posted callbacks, installing itself as the current SynchronizationContext.</summary>
    private sealed class SingleThreadContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
        private readonly Thread _thread;

        public SingleThreadContext()
        {
            this._thread = new Thread(this.Pump) { IsBackground = true, Name = "test-sync-context" };
            this._thread.Start();
            this.ThreadId = this._thread.ManagedThreadId;
        }

        public int ThreadId { get; }

        public override void Post(SendOrPostCallback d, object? state) => this._queue.Add((d, state));

        public Task<T> RunAsync<T>(Func<Task<T>> body)
        {
            TaskCompletionSource<T> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            this.Post(
                _ =>
                {
                    Task<T> task = body();
                    _ = task.ContinueWith(
                        t =>
                        {
                            if (t.IsFaulted)
                            {
                                _ = tcs.TrySetException(t.Exception.InnerExceptions);
                            }
                            else
                            {
                                _ = tcs.TrySetResult(t.Result);
                            }
                        },
                        TaskScheduler.Default);
                },
                null);
            return tcs.Task;
        }

        public void Dispose()
        {
            this._queue.CompleteAdding();
            this._thread.Join();
            this._queue.Dispose();
        }

        private void Pump()
        {
            SetSynchronizationContext(this);
            foreach ((SendOrPostCallback callback, object? state) in this._queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }
    }
}
