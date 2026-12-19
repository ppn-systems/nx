// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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

namespace Nx.UI.Tests;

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
    public async Task Characterization_ExpiredRowsAreHiddenButStayOnDisk()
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

        await store.DisposeAsync().ConfigureAwait(true);
        Assert.Equal(3L, CountRows(this.DbPath, "messages"));
    }

    [Fact]
    public async Task Characterization_NewerSchemaThrowsInvalidOperation()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        SqliteConnection.ClearAllPools();
        using (SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWrite;Pooling=False"))
        {
            await raw.OpenAsync().ConfigureAwait(true);
            using SqliteCommand cmd = raw.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 99";
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath)).ConfigureAwait(true);
        Assert.Contains("newer app version", ex.Message, StringComparison.Ordinal);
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
