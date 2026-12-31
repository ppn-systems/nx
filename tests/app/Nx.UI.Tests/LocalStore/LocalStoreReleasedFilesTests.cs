// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Chat.Messages;
using Nx.Shell.Services.Session;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>A store names the files that a removal, a recall or a short sync leaves without a message.</summary>
[Collection("Headless")]
public sealed class LocalStoreReleasedFilesTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d101");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000d102");
    private static readonly Guid s_object = Guid.Parse("01930000-0000-7000-8000-00000000d103");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(s_t0);
    private readonly List<ILocalWorkspaceStore> _stores = [];
    private readonly List<ReleasedFiles> _released = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ILocalWorkspaceStore store in _stores)
        {
            await store.DisposeAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removal_Learned_WithdrawsTheFile(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.UpsertMessagesAsync(s_room, [Stored(Message(), 2)]).ConfigureAwait(true);
        Assert.Empty(_released);

        _ = await store.UpsertPushedMessageAsync(s_room, Stored(Removed(), 3)).ConfigureAwait(true);

        ReleasedFiles files = Assert.Single(_released);
        Assert.Equal([s_object], files.Withdrawn);
        Assert.Empty(files.Dropped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recall_OfAStoredMessage_WithdrawsTheFile(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.UpsertMessagesAsync(s_room, [Stored(Message(), 2)]).ConfigureAwait(true);

        _ = await store.UpsertPushedMessageAsync(s_room, Stored(Message() with { IsRecalled = true, Attachment = null }, 3)).ConfigureAwait(true);

        Assert.Equal([s_object], Assert.Single(_released).Withdrawn);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ARowStoredAsRemovedOrRecalled_WrittenAgain_LooksForNothing(bool sqlite, bool recalled)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        ChatMessageItem row = Removed() with { IsRecalled = recalled };
        await store.UpsertMessagesAsync(s_room, [Stored(row, 2)]).ConfigureAwait(true);
        _ = Assert.Single(_released);

        await store.UpsertMessagesAsync(s_room, [Stored(row, 3)]).ConfigureAwait(true);

        _ = Assert.Single(_released);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removal_WhileAnotherRowUsesTheFile_ReleasesNothing(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        ChatMessageItem other = Message() with { MessageId = Guid.CreateVersion7(), RoomSeq = 3 };
        await store.UpsertMessagesAsync(s_room, [Stored(Message(), 2), Stored(other, 3)]).ConfigureAwait(true);

        _ = await store.UpsertPushedMessageAsync(s_room, Stored(Removed(), 4)).ConfigureAwait(true);

        Assert.Empty(_released);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ShortSync_DropsARow_AndItsFile(bool sqlite, bool conversation)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.UpsertMessagesAsync(s_room, [Stored(Message(), 2)]).ConfigureAwait(true);
        ChatMessageItem newer = Message() with { MessageId = Guid.CreateVersion7(), RoomSeq = 90, Attachment = null };

        if (conversation)
        {
            await store.ApplyConversationSyncAsync(s_room, [Stored(newer, 90)], 90, replaceRoomMessages: true).ConfigureAwait(true);
        }
        else
        {
            await store.ApplyRoomSyncAsync(s_room, [Stored(newer, 90)], replaceRoomMessages: true, new RoomRemovals(0, [])).ConfigureAwait(true);
        }

        ReleasedFiles files = Assert.Single(_released);
        Assert.Equal([s_object], files.Dropped);
        Assert.Empty(files.Withdrawn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShortSync_ThatBringsTheRowBack_ReleasesNothing(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.UpsertMessagesAsync(s_room, [Stored(Message(), 2)]).ConfigureAwait(true);

        await store.ApplyRoomSyncAsync(s_room, [Stored(Message(), 2)], replaceRoomMessages: true, new RoomRemovals(0, [])).ConfigureAwait(true);

        Assert.Empty(_released);
    }

    [Theory]
    [InlineData(RemovedFileKind.Picture)]
    [InlineData(RemovedFileKind.File)]
    public async Task Restart_KeepsThatTheFileWasRemoved(RemovedFileKind kind)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite: true).ConfigureAwait(true);
        await store.UpsertMessagesAsync(s_room, [Stored(Removed() with { RemovedFile = kind }, 3)]).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        _ = _stores.Remove(store);

        ILocalWorkspaceStore reopened = await this.OpenAsync(sqlite: true).ConfigureAwait(true);
        ChatMessageItem loaded = Assert.Single(await reopened.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));

        Assert.Equal((kind, s_object, "chữ còn lại"), (loaded.RemovedFile, loaded.RemovedFileObjectId, loaded.Body));
        Assert.Null(loaded.Attachment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadRooms_PreviewOfTheRemovedFile_IsNotKept(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.ReplaceRoomListAsync(
        [
            new ConversationRoomItem
            {
                RoomId = s_room,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh",
                LastSeq = 2,
                LastMessageSeq = 2,
                LastMessageSenderId = Guid.CreateVersion7(),
                LastMessagePreview = "ảnh-giả.png",
                LastActivityAtUtc = s_t0,
            },
        ]).ConfigureAwait(true);
        await store.UpsertMessagesAsync(s_room, [Stored(Message() with { Body = "ảnh-giả.png" }, 2)]).ConfigureAwait(true);

        _ = await store.UpsertPushedMessageAsync(s_room, Stored(Removed() with { Body = string.Empty }, 3)).ConfigureAwait(true);

        Assert.Equal(string.Empty, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).LastMessagePreview);
    }

    [Fact]
    public async Task CustomerStoreGate_PassesOnWhatTheOpenedStoreReleases()
    {
#pragma warning disable CA2000 // DisposeAsync disposes every store.
        CustomerStoreGate gate = new(null, ScopeKey, _time, isClosedAtStart: true);
#pragma warning restore CA2000
        gate.FilesReleased += _released.Add;
        InMemoryLocalWorkspaceStore opened = new(ScopeKey, _time);
        _stores.Add(opened);
        gate.Open(opened);

        await gate.UpsertMessagesAsync(s_room, [Stored(Removed(), 3)]).ConfigureAwait(true);

        Assert.Equal([s_object], Assert.Single(_released).Withdrawn);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "DisposeAsync disposes every store.")]
    private async Task<ILocalWorkspaceStore> OpenAsync(bool sqlite)
    {
        ILocalWorkspaceStore store = sqlite
            ? await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(_dir, "scope", "workspace.db"), _time).ConfigureAwait(true)
            : new InMemoryLocalWorkspaceStore(ScopeKey, _time);
        store.FilesReleased += _released.Add;
        _stores.Add(store);
        return store;
    }

    private static ChatMessageItem Message() => new()
    {
        MessageId = s_message,
        RoomId = s_room,
        RoomSeq = 2,
        SenderId = Guid.Parse("01930000-0000-7000-8000-00000000d104"),
        SenderName = "An",
        Body = "chữ còn lại",
        CreatedAtUtc = s_t0,
        Attachment = ChatAttachmentPreview.Create(s_object, "anh-gia.png", "image/png", 10),
    };

    private static ChatMessageItem Removed() => Message() with
    {
        Attachment = null,
        RemovedFile = RemovedFileKind.Picture,
        RemovedFileObjectId = s_object,
    };

    private static StoredMessage Stored(ChatMessageItem message, long modSeq) => new(message, modSeq);
}
