// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>Locks the atomic delta-sync member: messages and room cursor commit together or not at all.</summary>
[Collection("Headless")]
[SuppressMessage("Design", "CA1001", Justification = "DisposeAsync of IAsyncLifetime disposes the folder.")]
public sealed class LocalStoreRoomSyncTransactionTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly TempFolder _temp = new("nx-ws-");

    private SqliteLocalWorkspaceStore? _store;

    private string DbPath => Path.Combine(_temp.Path, "scope", "workspace.db");

    public async Task InitializeAsync()
        => this._store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);

    public async Task DisposeAsync()
    {
        if (this._store is not null)
        {
            await this._store.DisposeAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task ApplyRoomSync_Upsert_StoresMessagesAndAdvancesCursorToTheHighestModSeq()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();

        await store.ApplyRoomSyncAsync(room, Page(room, 3, 7, 5), replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);

        Assert.Equal(7L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(3, (await store.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task ApplyRoomSync_NeverMovesTheCursorBackwards()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 10).ConfigureAwait(true);

        await store.ApplyRoomSyncAsync(room, Page(room, 2, 7), replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);

        Assert.Equal(10L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyRoomSync_EmptyPage_LeavesCursorAndMessagesUntouched()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.ApplyRoomSyncAsync(room, Page(room, 4), replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);

        await store.ApplyRoomSyncAsync(room, [], replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);

        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        _ = Assert.Single(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyRoomSync_Replace_DropsPreviousRowsAndSetsCursor()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.ApplyRoomSyncAsync(room, Page(room, 1), replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);
        StoredMessage[] fresh = Page(room, 9);

        await store.ApplyRoomSyncAsync(room, fresh, replaceRoomMessages: true, new RoomRemovals(0, [])).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 10).ConfigureAwait(true);
        Assert.Equal([fresh[0].Message.MessageId], [.. loaded.Select(static m => m.MessageId)]);
        Assert.Equal(9L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyRoomSync_EmptyReplace_ClearsTheRoomAndKeepsTheCursor()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.ApplyRoomSyncAsync(room, Page(room, 6), replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);

        await store.ApplyRoomSyncAsync(room, [], replaceRoomMessages: true, new RoomRemovals(0, [])).ConfigureAwait(true);

        Assert.Empty(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
        Assert.Equal(6L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyRoomSync_CursorWriteFails_RollsBackTheMessageUpsert()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 4).ConfigureAwait(true);
        this.FailCursorWrites();

        _ = await Assert.ThrowsAsync<SqliteException>(
            () => store.ApplyRoomSyncAsync(room, Page(room, 5), replaceRoomMessages: false, new RoomRemovals(0, []))).ConfigureAwait(true);

        Assert.Empty(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyRoomSync_CursorWriteFails_RollsBackTheReplaceDelete()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        StoredMessage[] old = Page(room, 4);
        await store.ApplyRoomSyncAsync(room, old, replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);
        this.FailCursorWrites();

        _ = await Assert.ThrowsAsync<SqliteException>(
            () => store.ApplyRoomSyncAsync(room, Page(room, 8), replaceRoomMessages: true, new RoomRemovals(0, []))).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 10).ConfigureAwait(true);
        Assert.Equal([old[0].Message.MessageId], [.. loaded.Select(static m => m.MessageId)]);
        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyRoomSync_MessageWriteFails_LeavesCursorUntouched()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 4).ConfigureAwait(true);
        this.Raw("CREATE TRIGGER fail_msg BEFORE INSERT ON messages BEGIN SELECT RAISE(ABORT, 'x'); END");

        _ = await Assert.ThrowsAsync<SqliteException>(
            () => store.ApplyRoomSyncAsync(room, Page(room, 5), replaceRoomMessages: false, new RoomRemovals(0, []))).ConfigureAwait(true);

        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyRoomSync_InMemory_MatchesSqlite_ForUpsertReplaceAndCursor()
    {
        SqliteLocalWorkspaceStore sqlite = this._store!;
        InMemoryLocalWorkspaceStore memory = new(ScopeKey);
        await using (memory.ConfigureAwait(true))
        {
            Guid room = Guid.NewGuid();
            StoredMessage[] first = Page(room, 3, 7, 5);
            StoredMessage[] second = Page(room, 9);
            foreach (ILocalWorkspaceStore store in new ILocalWorkspaceStore[] { sqlite, memory })
            {
                await store.ApplyRoomSyncAsync(room, first, replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);
            }

            Assert.Equal<IEnumerable<Guid>>(
                (await sqlite.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Select(static m => m.MessageId),
                (await memory.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Select(static m => m.MessageId));
            Assert.Equal(7L, await sqlite.GetHighestModSeqAsync(room).ConfigureAwait(true));
            Assert.Equal(7L, await memory.GetHighestModSeqAsync(room).ConfigureAwait(true));

            await sqlite.ApplyRoomSyncAsync(room, second, replaceRoomMessages: true, new RoomRemovals(0, [])).ConfigureAwait(true);
            await memory.ApplyRoomSyncAsync(room, second, replaceRoomMessages: true, new RoomRemovals(0, [])).ConfigureAwait(true);

            Assert.Equal<IEnumerable<Guid>>(
                (await sqlite.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Select(static m => m.MessageId),
                (await memory.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Select(static m => m.MessageId));
            Assert.Equal(9L, await sqlite.GetHighestModSeqAsync(room).ConfigureAwait(true));
            Assert.Equal(9L, await memory.GetHighestModSeqAsync(room).ConfigureAwait(true));
        }
    }

    private static StoredMessage[] Page(Guid roomId, params long[] modSeqs)
        => [.. modSeqs.Select((seq, i) => new StoredMessage(
            new ChatMessageItem
            {
                MessageId = Guid.NewGuid(),
                RoomId = roomId,
                RoomSeq = seq,
                SenderId = Guid.NewGuid(),
                SenderName = "An",
                Body = $"m{seq}",
                CreatedAtUtc = s_t0.AddSeconds(i),
            },
            seq))];

    private void FailCursorWrites()
    {
        this.Raw("CREATE TRIGGER fail_sync_ins BEFORE INSERT ON room_sync_state BEGIN SELECT RAISE(ABORT, 'x'); END");
        this.Raw("CREATE TRIGGER fail_sync_upd BEFORE UPDATE ON room_sync_state BEGIN SELECT RAISE(ABORT, 'x'); END");
    }

    private void Raw(string sql)
    {
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWrite;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = sql;
        _ = cmd.ExecuteNonQuery();
    }
}
