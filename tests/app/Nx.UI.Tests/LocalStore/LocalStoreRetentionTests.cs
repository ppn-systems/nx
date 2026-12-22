// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
public sealed class LocalStoreRetentionTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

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
    public async Task Characterization_ExpiredRowsAreHiddenAndPurged()
    {
        FakeTimeProvider time = new(s_t0);
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await store.UpsertMessagesAsync(room,
        [
            new StoredMessage(Message(room, 1, "forever"), 1, 0),
            new StoredMessage(Message(room, 2, "later"), 2, s_t0.AddHours(1).ToUnixTimeMilliseconds()),
            new StoredMessage(Message(room, 3, "expired"), 3, s_t0.AddSeconds(-1).ToUnixTimeMilliseconds()),
        ]).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 50).ConfigureAwait(true);
        Assert.Equal([1L, 2L], loaded.Select(static m => m.RoomSeq));

        Assert.Equal(1, await store.PurgeExpiredAsync().ConfigureAwait(true));
        await store.DisposeAsync().ConfigureAwait(true);
        Assert.Equal(2L, CountRows(this.DbPath, "messages"));
    }

    [Fact]
    public async Task Characterization_SavedAttachmentRowOutlivesRoomRemoval()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        ChatMessageItem message = Message(room, 1, "hi");
        await store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "r",
            LastActivityAtUtc = s_t0,
        }).ConfigureAwait(true);
        await store.UpsertMessagesAsync(room, [new StoredMessage(message, 1, 0)]).ConfigureAwait(true);
        await store.SetSavedAttachmentPathAsync(message.MessageId, "/tmp/x").ConfigureAwait(true);
        await store.RemoveRoomAsync(room).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(1L, CountRows(this.DbPath, "saved_attachments"));
    }

    [Fact]
    public async Task PurgeExpiredAsync_DeletesExpiredRowsAndTheirSavedAttachments_KeepsOthers()
    {
        FakeTimeProvider time = new(s_t0);
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        long now = s_t0.ToUnixTimeMilliseconds();
        StoredMessage[] rows =
        [
            new StoredMessage(Message(room, 1, "a"), 1, 0),
            new StoredMessage(Message(room, 2, "b"), 2, s_t0.AddHours(1).ToUnixTimeMilliseconds()),
            new StoredMessage(Message(room, 3, "c"), 3, now - 1000),
            new StoredMessage(Message(room, 4, "d"), 4, now),
        ];
        await store.UpsertMessagesAsync(room, rows).ConfigureAwait(true);
        foreach (StoredMessage row in rows)
        {
            await store.SetSavedAttachmentPathAsync(row.Message.MessageId, "/tmp/" + row.Message.RoomSeq).ConfigureAwait(true);
        }

        await store.SetHighestModSeqAsync(room, 77).ConfigureAwait(true);
        Assert.Equal(2, await store.PurgeExpiredAsync().ConfigureAwait(true));
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 50).ConfigureAwait(true);
        Assert.Equal([1L, 2L], loaded.Select(static m => m.RoomSeq));
        Assert.Equal(77L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        await store.DisposeAsync().ConfigureAwait(true);
        Assert.Equal(2L, CountRows(this.DbPath, "messages"));
        Assert.Equal(2L, CountRows(this.DbPath, "saved_attachments"));
    }

    [Fact]
    public async Task OpenAsync_PurgesExpiredRowsAlreadyOnDisk()
    {
        FakeTimeProvider time = new(s_t0);
        SqliteLocalWorkspaceStore first = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await first.UpsertMessagesAsync(room,
        [
            new StoredMessage(Message(room, 1, "a"), 1, 0),
            new StoredMessage(Message(room, 2, "b"), 2, s_t0.AddMinutes(5).ToUnixTimeMilliseconds()),
            new StoredMessage(Message(room, 3, "c"), 3, s_t0.AddMinutes(6).ToUnixTimeMilliseconds()),
        ]).ConfigureAwait(true);
        await first.DisposeAsync().ConfigureAwait(true);
        Assert.Equal(3L, CountRows(this.DbPath, "messages"));

        time.Advance(TimeSpan.FromHours(1));
        _ = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Assert.Equal(1L, CountRows(this.DbPath, "messages"));
    }

    [Fact]
    public async Task Cadence_PurgesAfterWriteOnlyOncePerInterval()
    {
        FakeTimeProvider time = new(s_t0);
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        long t0 = s_t0.ToUnixTimeMilliseconds();

        // The open path purged at t0; the next purge is due at t0 + 15 min, so a write inside the interval never purges.
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 1, "A"), 1, t0 + 60_000)]).ConfigureAwait(true);
        time.Advance(TimeSpan.FromMinutes(2));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 2, "B"), 2, 0)]).ConfigureAwait(true);
        Assert.Equal(2L, CountRows(this.DbPath, "messages"));

        // Past the interval the next write purges A and schedules the following purge 15 min later.
        time.Advance(TimeSpan.FromMinutes(14));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 3, "C"), 3, t0 + (17 * 60_000) + 1)]).ConfigureAwait(true);
        Assert.Equal(2L, CountRows(this.DbPath, "messages"));

        // C expires at +17 min but the next purge is not due until +31 min.
        time.Advance(TimeSpan.FromMinutes(2));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 4, "D"), 4, 0)]).ConfigureAwait(true);
        Assert.Equal(3L, CountRows(this.DbPath, "messages"));

        time.Advance(TimeSpan.FromMinutes(16));
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 5, "E"), 5, 0)]).ConfigureAwait(true);
        Assert.Equal(3L, CountRows(this.DbPath, "messages"));
    }

    [Fact]
    public async Task PurgeExpiredAsync_BatchBounded_ContinuesOnNextCall()
    {
        FakeTimeProvider time = new(s_t0);
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        long future = s_t0.AddHours(1).ToUnixTimeMilliseconds();
        List<StoredMessage> rows = [.. Enumerable.Range(1, 5001).Select(i => new StoredMessage(Message(room, i, "m"), i, future))];
        await store.UpsertMessagesAsync(room, rows).ConfigureAwait(true);

        time.Advance(TimeSpan.FromHours(2));
        Assert.Equal(5000, await store.PurgeExpiredAsync().ConfigureAwait(true));
        Assert.Equal(1, await store.PurgeExpiredAsync().ConfigureAwait(true));
        Assert.Equal(0, await store.PurgeExpiredAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task PurgeExpiredAsync_KeyedDb_ExpiredBodyNeverAppearsInPlaintextOnDisk()
    {
        const string Marker = "Expired-Secret-Body-9f3a";
        FakeTimeProvider time = new(s_t0);
        byte[] key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, time, key).ConfigureAwait(true);
        this._stores.Add(store);
        Guid room = Guid.NewGuid();
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 1, Marker), 1, s_t0.AddMinutes(1).ToUnixTimeMilliseconds())]).ConfigureAwait(true);
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await store.PurgeExpiredAsync().ConfigureAwait(true));
        await store.DisposeAsync().ConfigureAwait(true);

        byte[] needle = System.Text.Encoding.UTF8.GetBytes(Marker);
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(this.DbPath)!, "workspace.db*"))
        {
            byte[] bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(true);
            Assert.True(bytes.AsSpan().IndexOf(needle) < 0, file);
        }

        byte[] header = (await File.ReadAllBytesAsync(this.DbPath).ConfigureAwait(true)).AsSpan(0, 16).ToArray();
        Assert.NotEqual(System.Text.Encoding.ASCII.GetBytes("SQLite format 3\0"), header);
    }

    [Fact]
    public async Task PurgeExpiredAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => store.PurgeExpiredAsync()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PurgeSelect_UsesExpiryIndexInsteadOfTableScan()
    {
        _ = await this.OpenStoreAsync().ConfigureAwait(true);
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = "EXPLAIN QUERY PLAN " + SqliteLocalWorkspaceStore.ExpiredIdsSql;
        _ = cmd.Parameters.AddWithValue("$now", 1L);
        _ = cmd.Parameters.AddWithValue("$limit", 10);
        List<string> details = [];
        using (SqliteDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(true))
        {
            while (await reader.ReadAsync().ConfigureAwait(true))
            {
                details.Add(reader.GetString(3));
            }
        }

        Assert.Contains(details, d => d.Contains("ix_messages_expiry", StringComparison.Ordinal));
        Assert.DoesNotContain(details, d => d.Contains("SCAN messages", StringComparison.Ordinal));
    }

    private static long CountRows(string dbPath, string table)
    {
        SqliteConnection.ClearAllPools();
        using SqliteConnection raw = new($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM " + table;
        return (long)cmd.ExecuteScalar()!;
    }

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

    private async Task<SqliteLocalWorkspaceStore> OpenStoreAsync(TimeProvider? time = null)
    {
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, time).ConfigureAwait(true);
        this._stores.Add(store);
        return store;
    }
}
