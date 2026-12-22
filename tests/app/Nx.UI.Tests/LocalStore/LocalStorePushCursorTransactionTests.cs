// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>Locks the atomic "upsert pushed message + advance contiguous cursor" store member on both stores.</summary>
[Collection("Headless")]
public sealed class LocalStorePushCursorTransactionTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

    private SqliteLocalWorkspaceStore? _store;

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    public async Task InitializeAsync()
        => this._store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);

    public async Task DisposeAsync()
    {
        if (this._store is not null)
        {
            await this._store.DisposeAsync().ConfigureAwait(true);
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
    public async Task UpsertPushedMessage_Contiguous_StoresMessageAndAdvancesCursor()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ChatMessageItem message = Message(room, "five");
        await store.SetHighestModSeqAsync(room, 4).ConfigureAwait(true);

        bool advanced = await store.UpsertPushedMessageAsync(room, new StoredMessage(message, 5, 0)).ConfigureAwait(true);

        Assert.True(advanced);
        Assert.Equal(5L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 10).ConfigureAwait(true);
        Assert.Equal(["five"], [.. System.Linq.Enumerable.Select(loaded, static m => m.Body)]);
    }

    [Fact]
    public async Task UpsertPushedMessage_Gap_StoresMessageButKeepsCursor()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SetHighestModSeqAsync(room, 2).ConfigureAwait(true);

        bool advanced = await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "four"), 4, 0)).ConfigureAwait(true);

        Assert.False(advanced);
        Assert.Equal(2L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        _ = Assert.Single(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_OlderThanCursor_NeverMovesCursorBackwards()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SetHighestModSeqAsync(room, 10).ConfigureAwait(true);

        bool advanced = await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5, 0)).ConfigureAwait(true);

        Assert.False(advanced);
        Assert.Equal(10L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_UpsertFails_CursorDoesNotAdvance()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SetHighestModSeqAsync(room, 4).ConfigureAwait(true);
        this.Raw("CREATE TRIGGER fail_msg BEFORE INSERT ON messages BEGIN SELECT RAISE(ABORT, 'x'); END");

        _ = await Assert.ThrowsAsync<SqliteException>(
            () => store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5, 0))).ConfigureAwait(true);

        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_CursorWriteFails_RollsBackTheMessage()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SetHighestModSeqAsync(room, 4).ConfigureAwait(true);
        this.Raw("CREATE TRIGGER fail_sync_ins BEFORE INSERT ON room_sync_state BEGIN SELECT RAISE(ABORT, 'x'); END");
        this.Raw("CREATE TRIGGER fail_sync_upd BEFORE UPDATE ON room_sync_state BEGIN SELECT RAISE(ABORT, 'x'); END");

        _ = await Assert.ThrowsAsync<SqliteException>(
            () => store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5, 0))).ConfigureAwait(true);

        Assert.Empty(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_OneCall_WritesMessageAndCursorRowsOnly()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SetHighestModSeqAsync(room, 4).ConfigureAwait(true);
        this.Raw("CREATE TABLE write_log(t TEXT)");
        foreach (string table in new[] { "messages", "room_sync_state" })
        {
            this.Raw($"CREATE TRIGGER log_ins_{table} AFTER INSERT ON {table} BEGIN INSERT INTO write_log VALUES('{table}'); END");
            this.Raw($"CREATE TRIGGER log_upd_{table} AFTER UPDATE ON {table} BEGIN INSERT INTO write_log VALUES('{table}'); END");
        }

        _ = await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5, 0)).ConfigureAwait(true);

        Assert.Equal(1L, this.Count("messages"));
        Assert.Equal(1L, this.Count("room_sync_state"));
        Assert.Equal(2L, this.Count(null));
    }

    [Fact]
    public async Task UpsertPushedMessage_SameContractOnInMemoryStore()
    {
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            Guid room = Guid.NewGuid();
            await store.SetHighestModSeqAsync(room, 4).ConfigureAwait(true);

            Assert.True(await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5, 0)).ConfigureAwait(true));
            Assert.Equal(5L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));

            Assert.False(await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "seven"), 7, 0)).ConfigureAwait(true));
            Assert.Equal(5L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));

            Assert.False(await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "two"), 2, 0)).ConfigureAwait(true));
            Assert.Equal(5L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
            Assert.Equal(3, (await store.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Count);
        }
    }

    private static ChatMessageItem Message(Guid roomId, string body) => new()
    {
        MessageId = Guid.NewGuid(),
        RoomId = roomId,
        RoomSeq = 1,
        SenderId = Guid.NewGuid(),
        SenderName = "An",
        Body = body,
        CreatedAtUtc = s_t0,
    };

    private void Raw(string sql)
    {
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWrite;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = sql;
        _ = cmd.ExecuteNonQuery();
    }

    private long Count(string? table)
    {
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = table is null ? "SELECT count(*) FROM write_log" : $"SELECT count(*) FROM write_log WHERE t = '{table}'";
        return (long)cmd.ExecuteScalar()!;
    }
}
