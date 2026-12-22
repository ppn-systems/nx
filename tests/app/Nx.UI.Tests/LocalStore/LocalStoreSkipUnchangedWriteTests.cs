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

[Collection("Headless")]
public sealed class LocalStoreSkipUnchangedWriteTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

    private SqliteLocalWorkspaceStore? _store;

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    public async Task InitializeAsync()
    {
        this._store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWrite;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        foreach (string table in new[] { "rooms", "messages" })
        {
            Exec(raw, "CREATE TABLE IF NOT EXISTS write_log(t TEXT)");
            Exec(raw, $"CREATE TRIGGER log_ins_{table} AFTER INSERT ON {table} BEGIN INSERT INTO write_log VALUES('{table}'); END");
            Exec(raw, $"CREATE TRIGGER log_upd_{table} AFTER UPDATE ON {table} BEGIN INSERT INTO write_log VALUES('{table}'); END");
        }
    }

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
    public async Task ReplaceRooms_IdenticalRepeat_WritesNothing_ChangedRoomWritesOne()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        List<ConversationRoomItem> rooms = [Room("a"), Room("b")];
        await store.ReplaceRoomsAsync(rooms).ConfigureAwait(true);
        long baseline = this.LogCount();
        Assert.Equal(2L, baseline);

        await store.ReplaceRoomsAsync([Room("a", rooms[0].RoomId), Room("b", rooms[1].RoomId)]).ConfigureAwait(true);
        Assert.Equal(baseline, this.LogCount());

        await store.ReplaceRoomsAsync([Room("a", rooms[0].RoomId), Room("b changed", rooms[1].RoomId)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, this.LogCount());
    }

    [Fact]
    public async Task UpsertMessages_SameRowTwice_WritesOnce_EditWithHigherModSeqWrites_LowerIgnored()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ChatMessageItem message = Message(room, "hello");
        await store.UpsertMessagesAsync(room, [new StoredMessage(message, 5, 0)]).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.UpsertMessagesAsync(room, [new StoredMessage(message, 5, 0)]).ConfigureAwait(true);
        Assert.Equal(baseline, this.LogCount());

        await store.UpsertMessagesAsync(room, [new StoredMessage(message with { Body = "edited" }, 6, 0)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, this.LogCount());

        await store.UpsertMessagesAsync(room, [new StoredMessage(message with { Body = "stale" }, 4, 0)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, this.LogCount());
    }

    [Fact]
    public async Task UpsertMessages_ContentChangeWithEqualModSeq_IsStillWritten()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ChatMessageItem message = Message(room, "hello");
        await store.UpsertMessagesAsync(room, [new StoredMessage(message, 5, 0)]).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.UpsertMessagesAsync(room, [new StoredMessage(message with { Body = "edited same mod" }, 5, 0)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, this.LogCount());

        await store.UpsertMessagesAsync(room, [new StoredMessage(message with { Body = "edited same mod" }, 5, 99_000)]).ConfigureAwait(true);
        Assert.Equal(baseline + 2, this.LogCount());
    }

    private static ConversationRoomItem Room(string title, Guid? id = null) => new()
    {
        RoomId = id ?? Guid.NewGuid(),
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = title,
        LastActivityAtUtc = s_t0,
    };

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

    private static void Exec(SqliteConnection connection, string sql)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        _ = cmd.ExecuteNonQuery();
    }

    private long LogCount()
    {
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM write_log";
        return (long)cmd.ExecuteScalar()!;
    }
}
