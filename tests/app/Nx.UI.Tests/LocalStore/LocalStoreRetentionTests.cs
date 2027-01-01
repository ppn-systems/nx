// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
[SuppressMessage("Design", "CA1001", Justification = "DisposeAsync of IAsyncLifetime disposes the folder.")]
public sealed class LocalStoreRetentionTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly TempFolder _temp = new("nx-ws-");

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
    public async Task Characterization_ExpiredRowsAreHiddenAndPurged()
    {
        FakeTimeProvider time = new(s_t0);
        DiskLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await store.UpsertMessagesAsync(room,
        [
            new StoredMessage(Message(room, 1, "forever"), 1),
            new StoredMessage(Message(room, 2, "later").EndingAt(s_t0.AddHours(1).ToUnixTimeMilliseconds()), 2),
            new StoredMessage(Message(room, 3, "expired").EndingAt(s_t0.AddSeconds(-1).ToUnixTimeMilliseconds()), 3),
        ]).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 50).ConfigureAwait(true);
        Assert.Equal([1L, 2L], loaded.Select(static m => m.RoomSeq));

        await PurgeByWritingAsync(store, time, room).ConfigureAwait(true);
        Assert.Equal(2, await CountAsync<MessageRow>(store).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_DeletesExpiredRowsAndTheirSavedAttachments_KeepsOthers()
    {
        FakeTimeProvider time = new(s_t0);
        DiskLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        long now = s_t0.ToUnixTimeMilliseconds();
        StoredMessage[] rows =
        [
            new StoredMessage(Message(room, 1, "a"), 1),
            new StoredMessage(Message(room, 2, "b").EndingAt(s_t0.AddHours(1).ToUnixTimeMilliseconds()), 2),
            new StoredMessage(Message(room, 3, "c").EndingAt(now - 1000), 3),
            new StoredMessage(Message(room, 4, "d").EndingAt(now), 4),
        ];
        await store.UpsertMessagesAsync(room, rows).ConfigureAwait(true);
        foreach (StoredMessage row in rows)
        {
            await store.SetSavedAttachmentPathAsync(row.Message.MessageId, "/tmp/" + row.Message.RoomSeq).ConfigureAwait(true);
        }

        await store.SeedCursorAsync(room, 77).ConfigureAwait(true);
        await PurgeByWritingAsync(store, time, room).ConfigureAwait(true);
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 50).ConfigureAwait(true);
        Assert.Equal([1L, 2L], loaded.Select(static m => m.RoomSeq));
        Assert.Equal(77L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(2, await CountAsync<MessageRow>(store).ConfigureAwait(true));
        Assert.Equal(2, await CountAsync<SavedPathRow>(store).ConfigureAwait(true));
    }

    [Fact]
    public async Task OpenAsync_PurgesExpiredRowsAlreadyOnDisk()
    {
        FakeTimeProvider time = new(s_t0);
        DiskLocalWorkspaceStore first = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await first.UpsertMessagesAsync(room,
        [
            new StoredMessage(Message(room, 1, "a"), 1),
            new StoredMessage(Message(room, 2, "b").EndingAt(s_t0.AddMinutes(5).ToUnixTimeMilliseconds()), 2),
            new StoredMessage(Message(room, 3, "c").EndingAt(s_t0.AddMinutes(6).ToUnixTimeMilliseconds()), 3),
        ]).ConfigureAwait(true);
        Assert.Equal(3, await CountAsync<MessageRow>(first).ConfigureAwait(true));
        await first.DisposeAsync().ConfigureAwait(true);

        time.Advance(TimeSpan.FromHours(1));
        DiskLocalWorkspaceStore second = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Assert.Equal(1, await CountAsync<MessageRow>(second).ConfigureAwait(true));
    }

    [Fact]
    public async Task Cadence_PurgesAfterWriteOnlyOncePerInterval()
    {
        FakeTimeProvider time = new(s_t0);
        DiskLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        long t0 = s_t0.ToUnixTimeMilliseconds();

        // The open path purged at t0; the next purge is due at t0 + 15 min, so a write inside the interval never purges.
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 1, "A").EndingAt(t0 + 60_000), 1)]).ConfigureAwait(true);
        time.Advance(TimeSpan.FromMinutes(2));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 2, "B"), 2)]).ConfigureAwait(true);
        Assert.Equal(2, await CountAsync<MessageRow>(store).ConfigureAwait(true));

        // Past the interval the next write purges A and schedules the following purge 15 min later.
        time.Advance(TimeSpan.FromMinutes(14));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 3, "C").EndingAt(t0 + (17 * 60_000) + 1), 3)]).ConfigureAwait(true);
        Assert.Equal(2, await CountAsync<MessageRow>(store).ConfigureAwait(true));

        // C expires at +17 min but the next purge is not due until +31 min.
        time.Advance(TimeSpan.FromMinutes(2));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 4, "D"), 4)]).ConfigureAwait(true);
        Assert.Equal(3, await CountAsync<MessageRow>(store).ConfigureAwait(true));

        time.Advance(TimeSpan.FromMinutes(16));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 5, "E"), 5)]).ConfigureAwait(true);
        Assert.Equal(3, await CountAsync<MessageRow>(store).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_BatchBounded_ContinuesOnNextWrite()
    {
        FakeTimeProvider time = new(s_t0);
        DiskLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        long future = s_t0.AddHours(1).ToUnixTimeMilliseconds();
        List<StoredMessage> rows = [.. Enumerable.Range(1, 5001).Select(i => new StoredMessage(Message(room, i, "m").EndingAt(future), i))];
        await store.UpsertMessagesAsync(room, rows).ConfigureAwait(true);

        time.Advance(TimeSpan.FromHours(2));
        await store.UpsertMessagesAsync(room, []).ConfigureAwait(true);
        Assert.Equal(1, await CountAsync<MessageRow>(store).ConfigureAwait(true));
        await store.UpsertMessagesAsync(room, []).ConfigureAwait(true);
        Assert.Equal(0, await CountAsync<MessageRow>(store).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_KeyedDb_ExpiredBodyNeverAppearsInPlaintextOnDisk()
    {
        const string Marker = "Expired-Secret-Body-9f3a";
        FakeTimeProvider time = new(s_t0);
        byte[] key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, time, key).ConfigureAwait(true);
        this._stores.Add(store);
        Guid room = Guid.NewGuid();
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 1, Marker).EndingAt(s_t0.AddMinutes(1).ToUnixTimeMilliseconds()), 1)]).ConfigureAwait(true);
        await PurgeByWritingAsync(store, time, room).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);

        byte[] needle = System.Text.Encoding.UTF8.GetBytes(Marker);
        foreach (string file in Directory.GetFiles(this.DbPath, "*", SearchOption.AllDirectories))
        {
            byte[] bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(true);
            Assert.True(bytes.AsSpan().IndexOf(needle) < 0, file);
        }
    }

    /// <summary>Moves past the purge interval and writes nothing, which runs the purge a write runs.</summary>
    private static async Task PurgeByWritingAsync(DiskLocalWorkspaceStore store, FakeTimeProvider time, Guid room)
    {
        time.Advance(TimeSpan.FromMinutes(16));
        await store.UpsertMessagesAsync(room, []).ConfigureAwait(true);
    }

    private static async Task<int> CountAsync<TRow>(DiskLocalWorkspaceStore store)
        where TRow : struct, Nalix.Database.Abstractions.Schema.IKeyedTableRow<TRow, Guid>
        => (await StoreProbe.RowsAsync<TRow>(store).ConfigureAwait(true)).Count;

    private static ChatMessageItem Message(Guid roomId, long seq, string body) => new()
    {
        MessageId = Guid.NewGuid(),
        RoomId = roomId,
        RoomSeq = seq,
        SenderId = Guid.NewGuid(),
        SenderName = "An",
        Body = body,
        CreatedAtUtc = s_t0,
    };

    private async Task<DiskLocalWorkspaceStore> OpenStoreAsync(TimeProvider? time = null)
    {
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, time).ConfigureAwait(true);
        this._stores.Add(store);
        return store;
    }
}
