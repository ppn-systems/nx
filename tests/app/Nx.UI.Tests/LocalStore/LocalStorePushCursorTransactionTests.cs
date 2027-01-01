// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>Locks the atomic "upsert pushed message + advance contiguous cursor" store member on both stores.</summary>
[Collection("Headless")]
[SuppressMessage("Design", "CA1001", Justification = "DisposeAsync of IAsyncLifetime disposes the folder.")]
public sealed class LocalStorePushCursorTransactionTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly TempFolder _temp = new("nx-ws-");

    private readonly TestDisk _disk = new();

    private DiskLocalWorkspaceStore? _store;

    private string DbPath => Path.Combine(_temp.Path, "scope", "store-1");

    public async Task InitializeAsync()
        => this._store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, null, null, _disk.Settings).ConfigureAwait(true);

    public async Task DisposeAsync()
    {
        if (this._store is not null)
        {
            await this._store.DisposeAsync().ConfigureAwait(true);
        }

        _temp.Dispose();
    }

    [Fact]
    public async Task UpsertPushedMessage_Contiguous_StoresMessageAndAdvancesCursor()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ChatMessageItem message = Message(room, "five");
        await store.SeedCursorAsync(room, 4).ConfigureAwait(true);

        bool advanced = await store.UpsertPushedMessageAsync(room, new StoredMessage(message, 5)).ConfigureAwait(true);

        Assert.True(advanced);
        Assert.Equal(5L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 10).ConfigureAwait(true);
        Assert.Equal(["five"], [.. System.Linq.Enumerable.Select(loaded, static m => m.Body)]);
    }

    [Fact]
    public async Task UpsertPushedMessage_Gap_StoresMessageButKeepsCursor()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 2).ConfigureAwait(true);

        bool advanced = await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "four"), 4)).ConfigureAwait(true);

        Assert.False(advanced);
        Assert.Equal(2L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        _ = Assert.Single(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_OlderThanCursor_NeverMovesCursorBackwards()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 10).ConfigureAwait(true);

        bool advanced = await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5)).ConfigureAwait(true);

        Assert.False(advanced);
        Assert.Equal(10L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_UpsertFails_CursorDoesNotAdvance()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 4).ConfigureAwait(true);
        await _disk.FillAsync(store).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<IOException>(
            () => store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, new string('x', 2 * TestDisk.RoomLeft)), 5))).ConfigureAwait(true);

        await _disk.FreeAsync(store).ConfigureAwait(true);
        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        Assert.Empty(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_CursorWriteFails_RollsBackTheMessage()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 4).ConfigureAwait(true);
        await _disk.RefuseAsync(store).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<IOException>(
            () => store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5))).ConfigureAwait(true);

        await _disk.FreeAsync(store).ConfigureAwait(true);
        Assert.Empty(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
        Assert.Equal(4L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertPushedMessage_OneCall_WritesMessageAndCursorRowsOnly()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        await store.SeedCursorAsync(room, 4).ConfigureAwait(true);
        StoreProbe.RowCounter messages = new();
        StoreProbe.RowCounter cursors = new();
        await StoreProbe.CountAsync<MessageRow>(store, messages).ConfigureAwait(true);
        await StoreProbe.CountAsync<CursorRow>(store, cursors).ConfigureAwait(true);

        _ = await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5)).ConfigureAwait(true);

        Assert.Equal(1L, messages.Count);
        Assert.Equal(1L, cursors.Count);
    }

    [Fact]
    public async Task UpsertPushedMessage_SameContractOnInMemoryStore()
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            Guid room = Guid.NewGuid();
            await store.SeedCursorAsync(room, 4).ConfigureAwait(true);

            Assert.True(await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "five"), 5)).ConfigureAwait(true));
            Assert.Equal(5L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));

            Assert.False(await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "seven"), 7)).ConfigureAwait(true));
            Assert.Equal(5L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));

            Assert.False(await store.UpsertPushedMessageAsync(room, new StoredMessage(Message(room, "two"), 2)).ConfigureAwait(true));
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
}
