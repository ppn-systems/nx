// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
[SuppressMessage("Design", "CA1001", Justification = "DisposeAsync of IAsyncLifetime disposes the folder.")]
public sealed class LocalStoreSkipUnchangedWriteTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly TempFolder _temp = new("nx-ws-");

    private readonly StoreProbe.RowCounter _written = new();

    private DiskLocalWorkspaceStore? _store;

    private string DbPath => Path.Combine(_temp.Path, "scope", "store-1");

    public async Task InitializeAsync()
    {
        this._store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        await StoreProbe.CountAsync<RoomRow>(this._store, _written).ConfigureAwait(true);
        await StoreProbe.CountAsync<MessageRow>(this._store, _written).ConfigureAwait(true);
    }

    public async Task DisposeAsync()
    {
        if (this._store is not null)
        {
            await this._store.DisposeAsync().ConfigureAwait(true);
        }

        _temp.Dispose();
    }

    [Fact]
    public async Task ReplaceRooms_IdenticalRepeat_WritesNothing_ChangedRoomWritesOne()
    {
        DiskLocalWorkspaceStore store = this._store!;
        List<ConversationRoomItem> rooms = [Room("a"), Room("b")];
        await store.ReplaceRoomListAsync(rooms).ConfigureAwait(true);
        long baseline = _written.Count;
        Assert.Equal(2L, baseline);

        await store.ReplaceRoomListAsync([Room("a", rooms[0].RoomId), Room("b", rooms[1].RoomId)]).ConfigureAwait(true);
        Assert.Equal(baseline, _written.Count);

        await store.ReplaceRoomListAsync([Room("a", rooms[0].RoomId), Room("b changed", rooms[1].RoomId)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, _written.Count);
    }

    [Fact]
    public async Task UpsertMessages_SameRowTwice_WritesOnce_EditWithHigherModSeqWrites_LowerIgnored()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ChatMessageItem message = Message(room, "hello");
        await store.UpsertMessagesAsync(room, [new StoredMessage(message, 5)]).ConfigureAwait(true);
        long baseline = _written.Count;

        await store.UpsertMessagesAsync(room, [new StoredMessage(message, 5)]).ConfigureAwait(true);
        Assert.Equal(baseline, _written.Count);

        await store.UpsertMessagesAsync(room, [new StoredMessage(message with { Body = "edited" }, 6)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, _written.Count);

        await store.UpsertMessagesAsync(room, [new StoredMessage(message with { Body = "stale" }, 4)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, _written.Count);
    }

    [Fact]
    public async Task UpsertMessages_ContentChangeWithEqualModSeq_IsStillWritten()
    {
        DiskLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ChatMessageItem message = Message(room, "hello");
        await store.UpsertMessagesAsync(room, [new StoredMessage(message, 5)]).ConfigureAwait(true);
        long baseline = _written.Count;

        await store.UpsertMessagesAsync(room, [new StoredMessage(message with { Body = "edited same mod" }, 5)]).ConfigureAwait(true);
        Assert.Equal(baseline + 1, _written.Count);

        await store.UpsertMessagesAsync(room, [new StoredMessage((message with { Body = "edited same mod" }).EndingAt(99_000), 5)]).ConfigureAwait(true);
        Assert.Equal(baseline + 2, _written.Count);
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
}
