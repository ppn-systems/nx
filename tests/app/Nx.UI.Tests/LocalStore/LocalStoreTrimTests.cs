// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
public sealed class LocalStoreTrimTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";
    private const int Keep = DiskLocalWorkspaceStore.RetainedMessagesPerRoom;
    private const int Batch = DiskLocalWorkspaceStore.TrimBatchSize;

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));
    private readonly List<DiskLocalWorkspaceStore> _stores = [];
    private readonly FakeTimeProvider _time = new(s_t0);

    private string DbPath => Path.Combine(_dir, "scope", "store-1");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (DiskLocalWorkspaceStore store in _stores)
        {
            await store.DisposeAsync().ConfigureAwait(true);
        }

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

    [Fact]
    public void RetainedRows_AreWellAboveWhatTheAppReads()
        => Assert.True(Keep >= 2 * Nx.Shell.Services.Rooms.RoomSyncSessionService.CachedMessageLimit);

    [Fact]
    public async Task Trim_LeavesTheNewestRowsOfEveryInternalAndCustomerRoom()
    {
        int[] sizes = [0, Keep - 1, Keep, Keep + 1, 1500];
        List<(Guid Room, int Size)> rooms = [];
        DiskLocalWorkspaceStore seed = await this.OpenAsync().ConfigureAwait(true);
        foreach (WorkspaceSection section in new[] { WorkspaceSection.InternalChat, WorkspaceSection.Omnichannel })
        {
            foreach (int size in sizes)
            {
                ConversationRoomItem room = Room(section, lastSeq: size);
                await seed.UpsertRoomAsync(room).ConfigureAwait(true);
                await seed.UpsertMessagesAsync(room.RoomId, Messages(room.RoomId, 1, size)).ConfigureAwait(true);
                rooms.Add((room.RoomId, size));
            }
        }

        await seed.DisposeAsync().ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        await this.TrimAsync(store).ConfigureAwait(true);

        foreach ((Guid room, int size) in rooms)
        {
            int kept = Math.Min(size, Keep);
            IReadOnlyDictionary<Guid, long> left = await store.GetRoomSeqsAsync(room).ConfigureAwait(true);
            Assert.Equal(Enumerable.Range(size - kept + 1, kept).Select(static i => (long)i), left.Values.Order());
        }
    }

    [Fact]
    public async Task Trim_KeepsWhatIsNotARowItTrims_AndLeavesTheCursorAndTheRoomList()
    {
        ConversationRoomItem room = Room(WorkspaceSection.InternalChat, lastSeq: 450);
        Guid id = room.RoomId;
        List<StoredMessage> rows = Messages(id, 1, 450);
        Guid trimmed = rows[0].Message.MessageId;
        Guid keptSaved = rows[^1].Message.MessageId;
        rows[^1] = rows[^1] with
        {
            Message = rows[^1].Message with { QuoteReply = new QuoteReplyPreview(trimmed, "An", "quoted words") },
        };
        StoredMessage unconfirmed = new(Message(id, 0, "not sent yet"), 0);
        // Both are stored when the open purges and ended when the trim runs: one among the newest rows, one below them.
        long soon = s_t0.AddSeconds(1).ToUnixTimeMilliseconds();
        rows[9] = rows[9] with { Message = rows[9].Message.EndingAt(soon) };
        rows[440] = rows[440] with { Message = rows[440].Message.EndingAt(soon) };
        RoomDraftState draft = new("half a sentence", null, ComposerMode.PublicReply);

        DiskLocalWorkspaceStore seed = await this.OpenAsync().ConfigureAwait(true);
        await seed.UpsertRoomAsync(room).ConfigureAwait(true);
        await seed.UpsertMessagesAsync(id, [unconfirmed, .. rows]).ConfigureAwait(true);
        await seed.SaveDraftAsync(id, draft).ConfigureAwait(true);
        await seed.SetSavedAttachmentPathAsync(trimmed, "/tmp/old-file").ConfigureAwait(true);
        await seed.SetSavedAttachmentPathAsync(keptSaved, "/tmp/new-file").ConfigureAwait(true);
        await seed.SeedCursorAsync(id, 9000).ConfigureAwait(true);
        await seed.DisposeAsync().ConfigureAwait(true);

        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        List<string> roomsBefore = await RoomPayloadsAsync(store).ConfigureAwait(true);
        List<CursorRow> cursorBefore = await StoreProbe.RowsAsync<CursorRow>(store).ConfigureAwait(true);

        await this.TrimAsync(store).ConfigureAwait(true);

        // 448 unexpired rows: the newest 400 of them are 50..450 without 441; 10 is ended and left to the purge.
        IReadOnlyDictionary<Guid, long> left = await store.GetRoomSeqsAsync(id).ConfigureAwait(true);
        Assert.Equal([10L, .. Enumerable.Range(50, 401).Select(static i => (long)i)], left.Values.Order());
        _ = Assert.Single(await StoreProbe.RowsAsync<MessageRow>(store).ConfigureAwait(true), static r => r.Order == 0);
        Assert.Equal(draft, (await store.LoadDraftsAsync().ConfigureAwait(true))[id]);
        IReadOnlyDictionary<Guid, string> paths = await store.LoadSavedAttachmentPathsAsync().ConfigureAwait(true);
        Assert.Equal("/tmp/old-file", paths[trimmed]);
        Assert.Equal("/tmp/new-file", paths[keptSaved]);
        Assert.Equal(id, Assert.Single(await StoreProbe.RowsAsync<SavedPathRow>(store).ConfigureAwait(true), r => r.Id == trimmed).RoomId);
        ChatMessageItem reply = (await store.LoadMessagesAsync(id, 1).ConfigureAwait(true)).Single();
        Assert.Equal("quoted words", reply.QuoteReply!.Snippet);
        Assert.Equal(roomsBefore, await RoomPayloadsAsync(store).ConfigureAwait(true));
        Assert.Equal(cursorBefore, await StoreProbe.RowsAsync<CursorRow>(store).ConfigureAwait(true));

        // The saved path still belongs to its room, so it leaves with the room.
        await store.RemoveRoomAsync(id).ConfigureAwait(true);
        Assert.Empty(await store.LoadSavedAttachmentPathsAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ChangeToATrimmedMessage_LeavesTheNewestRowsAsTheyWere()
    {
        ConversationRoomItem chat = Room(WorkspaceSection.InternalChat, lastSeq: 500);
        ConversationRoomItem customer = Room(WorkspaceSection.Omnichannel, lastSeq: 500);
        List<StoredMessage> chatRows = Messages(chat.RoomId, 1, 500);
        List<StoredMessage> customerRows = Messages(customer.RoomId, 1, 500);
        DiskLocalWorkspaceStore seed = await this.OpenAsync().ConfigureAwait(true);
        await seed.UpsertRoomAsync(chat).ConfigureAwait(true);
        await seed.UpsertRoomAsync(customer).ConfigureAwait(true);
        await seed.UpsertMessagesAsync(chat.RoomId, chatRows).ConfigureAwait(true);
        await seed.UpsertMessagesAsync(customer.RoomId, customerRows).ConfigureAwait(true);
        await seed.DisposeAsync().ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        await this.TrimAsync(store).ConfigureAwait(true);
        List<(Guid, string)> chatBefore = await Shown(store, chat.RoomId).ConfigureAwait(true);
        List<(Guid, string)> customerBefore = await Shown(store, customer.RoomId).ConfigureAwait(true);

        // A reaction, an edit and a recall of rows the trim took: each comes as the whole row with a new change number.
        static StoredMessage[] Changes(List<StoredMessage> rows) =>
        [
            new(rows[0].Message with { Reactions = [new ReactionSummaryItem("👍", 1, false)] }, 901),
            new(rows[1].Message with { Body = "edited", IsEdited = true }, 902),
            new(rows[2].Message with { Body = string.Empty, IsRecalled = true }, 903),
        ];
        await store.ApplyRoomSyncAsync(chat.RoomId, Changes(chatRows), replaceRoomMessages: false, new RoomRemovals(0, [])).ConfigureAwait(true);
        await store.ApplyConversationSyncAsync(customer.RoomId, Changes(customerRows), 903, replaceRoomMessages: false).ConfigureAwait(true);

        Assert.Equal(chatBefore, await Shown(store, chat.RoomId).ConfigureAwait(true));
        // In an internal room the three rows are stored again, below the kept block, until the next open's trim.
        Assert.Equal(
            [1L, 2L, 3L, .. Enumerable.Range(500 - Keep + 1, Keep).Select(static i => (long)i)],
            (await store.GetRoomSeqsAsync(chat.RoomId).ConfigureAwait(true)).Values.Order());
        Assert.Equal(customerBefore, await Shown(store, customer.RoomId).ConfigureAwait(true));
        Assert.Equal(Keep, (await store.GetRoomSeqsAsync(customer.RoomId).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task ReadQueuedDuringATrimOfManyRows_IsAnsweredBeforeTheTrimIsDone()
    {
        _ = await this.SeedRoomAsync(Keep + 20_000).ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        using SemaphoreSlim batchDone = new(0);
        using SemaphoreSlim goOn = new(0);
        store.TrimBatchDone = _ =>
        {
            _ = batchDone.Release();
            Assert.True(goOn.Wait(s_patience));
        };

        _time.Advance(DiskLocalWorkspaceStore.TrimDelay);
        Assert.True(await batchDone.WaitAsync(s_patience).ConfigureAwait(true));
        Task<IReadOnlyList<ConversationRoomItem>> read = store.LoadRoomsAsync();
        _ = goOn.Release();

        // The second batch is held on the store's thread: only what ran before it can have completed.
        Assert.True(await batchDone.WaitAsync(s_patience).ConfigureAwait(true));
        _ = Assert.Single(await read.WaitAsync(s_patience).ConfigureAwait(true));
        Assert.False(store.Trimming.IsCompleted);

        // The rest of the trim is not waited for: how long it takes is the disk's matter, and closing ends it.
        store.TrimBatchDone = null;
        _ = goOn.Release();
    }

    [Fact]
    public async Task ATrimThatFails_StillClosesTheEngineAndZeroesTheKey()
    {
        byte[] key = [.. Enumerable.Range(1, 32).Select(static n => (byte)n)];
        Guid room = await this.SeedRoomAsync(1500, key).ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await this.OpenAsync(key).ConfigureAwait(true);
        byte[] held = (byte[])typeof(DiskLocalWorkspaceStore).GetField("_key", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(store)!;
        store.TrimBatchDone = static _ => throw new NotSupportedException("Invented failure.");

        _time.Advance(DiskLocalWorkspaceStore.TrimDelay);
        _ = await Assert.ThrowsAsync<NotSupportedException>(() => store.Trimming.WaitAsync(s_patience)).ConfigureAwait(true);
        await store.DisposeAsync().AsTask().WaitAsync(s_patience).ConfigureAwait(true);

        Assert.All(held, static b => Assert.Equal(0, b));

        // The folder opens again: the engine let go of it.
        DiskLocalWorkspaceStore next = await this.OpenAsync(key).ConfigureAwait(true);
        await using (next.ConfigureAwait(true))
        {
            Assert.NotEmpty(await next.GetRoomSeqsAsync(room).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task DisposeDuringATrim_ReturnsAfterTheBatchAtWork_AndTheNextOpenFinishes()
    {
        Guid room = await this.SeedRoomAsync(1500).ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);
        using SemaphoreSlim batchDone = new(0);
        using SemaphoreSlim goOn = new(0);
        List<int> batches = [];
        store.TrimBatchDone = removed =>
        {
            batches.Add(removed);
            _ = batchDone.Release();
            Assert.True(goOn.Wait(s_patience));
        };

        _time.Advance(DiskLocalWorkspaceStore.TrimDelay);
        Assert.True(await batchDone.WaitAsync(s_patience).ConfigureAwait(true));
        Task closing = store.DisposeAsync().AsTask();
        _ = goOn.Release(100);
        await closing.WaitAsync(s_patience).ConfigureAwait(true);

        Assert.Equal([Batch], batches);
        Assert.True(store.Trimming.IsCompletedSuccessfully);
        // One block up to the newest: the batch took the oldest rows and left no hole.
        DiskLocalWorkspaceStore next = await this.OpenAsync().ConfigureAwait(true);
        Assert.Equal(
            Enumerable.Range(Batch + 1, 1500 - Batch).Select(static i => (long)i),
            (await next.GetRoomSeqsAsync(room).ConfigureAwait(true)).Values.Order());

        await this.TrimAsync(next).ConfigureAwait(true);
        Assert.Equal(Keep, (await next.GetRoomSeqsAsync(room).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task FailingWriteDuringATrim_EndsItQuietly_AndTheNextOpenFinishes()
    {
        Guid room = await this.SeedRoomAsync(1500).ConfigureAwait(true);
        TestDisk disk = new();
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, null, null, disk.SettingsAt(_time)).ConfigureAwait(true);
        _stores.Add(store);

        // The disk fills once the first batch is committed: the second, from sequence 501, is refused.
        store.TrimBatchDone = _ => disk.FillNow();
        await this.TrimAsync(store).ConfigureAwait(true);

        Assert.True(store.Trimming.IsCompletedSuccessfully);
        IReadOnlyDictionary<Guid, long> left = await store.GetRoomSeqsAsync(room).ConfigureAwait(true);
        Assert.Equal(Enumerable.Range(501, 1000).Select(static i => (long)i), left.Values.Order());
        await store.DisposeAsync().ConfigureAwait(true);

        DiskLocalWorkspaceStore next = await this.OpenAsync().ConfigureAwait(true);
        await this.TrimAsync(next).ConfigureAwait(true);
        Assert.Equal(Keep, (await next.GetRoomSeqsAsync(room).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task DisposeBeforeATrimStarts_RemovesNothing()
    {
        _ = await this.SeedRoomAsync(Keep + 10).ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await this.OpenAsync().ConfigureAwait(true);

        await store.DisposeAsync().ConfigureAwait(true);

        Assert.True(store.Trimming.IsCompletedSuccessfully);
        DiskLocalWorkspaceStore next = await this.OpenAsync().ConfigureAwait(true);
        Assert.Equal(Keep + 10, (await StoreProbe.RowsAsync<MessageRow>(next).ConfigureAwait(true)).Count);
    }

    private async Task<Guid> SeedRoomAsync(int count, byte[]? key = null)
    {
        ConversationRoomItem room = Room(WorkspaceSection.InternalChat, lastSeq: count);
        DiskLocalWorkspaceStore seed = await this.OpenAsync(key).ConfigureAwait(true);
        await seed.UpsertRoomAsync(room).ConfigureAwait(true);
        await seed.UpsertMessagesAsync(room.RoomId, Messages(room.RoomId, 1, count)).ConfigureAwait(true);
        await seed.DisposeAsync().ConfigureAwait(true);
        return room.RoomId;
    }

    private async Task<DiskLocalWorkspaceStore> OpenAsync(byte[]? key = null)
    {
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, _time, key).ConfigureAwait(true);
        _stores.Add(store);
        return store;
    }

    private async Task TrimAsync(DiskLocalWorkspaceStore store)
    {
        _time.Advance(DiskLocalWorkspaceStore.TrimDelay);
        await store.Trimming.WaitAsync(s_patience).ConfigureAwait(true);
    }

    private static async Task<List<(Guid, string)>> Shown(DiskLocalWorkspaceStore store, Guid room)
        => [.. (await store.LoadMessagesAsync(room, 200).ConfigureAwait(true)).Select(static m => (m.MessageId, m.Body))];

    private static async Task<List<string>> RoomPayloadsAsync(DiskLocalWorkspaceStore store)
        => [.. (await StoreProbe.RowsAsync<RoomRow>(store).ConfigureAwait(true)).Select(static r => System.Text.Encoding.UTF8.GetString(r.Payload))];

    private static ConversationRoomItem Room(WorkspaceSection section, long lastSeq) => new()
    {
        RoomId = Guid.NewGuid(),
        Section = section,
        Kind = ConversationKind.PublicChannel,
        Title = "room",
        LastMessageSeq = lastSeq,
        LastMessagePreview = "m",
        LastActivityAtUtc = s_t0,
    };

    private static List<StoredMessage> Messages(Guid room, int from, int count)
        => [.. Enumerable.Range(from, count).Select(i => new StoredMessage(Message(room, i, "m"), i))];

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
}
