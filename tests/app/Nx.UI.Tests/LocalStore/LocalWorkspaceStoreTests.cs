// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Storage;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
public sealed class LocalWorkspaceStoreTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";
    // Regression tripwire for an order-of-magnitude slowdown (about 25x the ~10 ms seen on slow runners), not a performance claim.
    private const double WarmLoadMedianBudgetMs = 250;

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    private readonly List<ILocalWorkspaceStore> _stores = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ILocalWorkspaceStore store in this._stores)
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

    private async Task<SqliteLocalWorkspaceStore> OpenStoreAsync(TimeProvider? time = null)
    {
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, time).ConfigureAwait(true);
        this._stores.Add(store);
        return store;
    }

    private InMemoryLocalWorkspaceStore NewMemoryStore()
    {
        InMemoryLocalWorkspaceStore store = new();
        this._stores.Add(store);
        return store;
    }

    [Fact]
    public async Task OpenAsync_CreatesWorkspaceDbWithUserVersion1()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        Assert.True(File.Exists(this.DbPath));
        Assert.Equal(ScopeKey, store.ScopeKey);

        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        Assert.Equal(LocalStoreSchema.CurrentVersion, Scalar(raw, "PRAGMA user_version"));
        List<string> tables = [];
        using (SqliteCommand cmd = raw.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name";
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
            while (await reader.ReadAsync().ConfigureAwait(true))
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.Equal(
            ["drafts", "kv", "labels", "member_names", "members", "messages", "room_sync_state", "rooms", "saved_attachments"],
            tables);
    }

    [Fact]
    public void ClientStoragePaths_GetWorkspaceDatabasePath_RejectsNonHexScopeKey()
    {
        _ = Assert.Throws<ArgumentException>(() => ClientStoragePaths.GetWorkspaceDatabasePath("../../etc"));
        _ = Assert.Throws<ArgumentException>(() => ClientStoragePaths.GetWorkspaceDatabasePath("0123456789ABCDEF"));
        _ = Assert.Throws<ArgumentException>(() => ClientStoragePaths.GetWorkspaceDatabasePath("0123456789abcde"));
        _ = Assert.Throws<ArgumentException>(() => ClientStoragePaths.GetWorkspaceDatabasePath("0123456789abcdef\n"));

        string path = ClientStoragePaths.GetWorkspaceDatabasePath(ScopeKey);
        Assert.EndsWith(Path.Combine("scopes", ScopeKey, "workspace.db"), path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rooms_RoundTrip_OrderedByLastActivityDesc_AndAvatarBytesNotPersisted()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        ConversationRoomItem older = Room("older", s_t0);
        ConversationRoomItem newer = Room("newer", s_t0.AddMinutes(5)) with { AvatarBytes = [1, 2, 3], UnreadCount = 4 };
        await store.ReplaceRoomsAsync([older, newer]).ConfigureAwait(true);

        IReadOnlyList<ConversationRoomItem> loaded = await store.LoadRoomsAsync().ConfigureAwait(true);
        Assert.Equal(["newer", "older"], loaded.Select(static r => r.Title));
        Assert.Equal(4, loaded[0].UnreadCount);
        Assert.Null(loaded[0].AvatarBytes);
        Assert.Equal(newer.RoomId, loaded[0].RoomId);
        Assert.Equal(newer.LastActivityAtUtc, loaded[0].LastActivityAtUtc);

        Assert.DoesNotContain("AvatarBytes", AllPayloads(this.DbPath, "rooms"), StringComparison.Ordinal);

        await store.ReplaceMembersAsync(newer.RoomId, [new ConversationMemberItem { MemberId = Guid.NewGuid(), DisplayName = "An", AvatarBytes = [4, 5, 6] }]).ConfigureAwait(true);
        Assert.Null(Assert.Single(await store.LoadMembersAsync(newer.RoomId).ConfigureAwait(true)).AvatarBytes);
        Assert.DoesNotContain("AvatarBytes", AllPayloads(this.DbPath, "members"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplaceRoomsAsync_RemovesMissingRoomsAndCascadesMessagesMembersDraftsSyncState()
    {
        await Cascade(await this.OpenStoreAsync()).ConfigureAwait(true);
        await Cascade(this.NewMemoryStore()).ConfigureAwait(true);
    }

    [Fact]
    public async Task UpsertMessagesAsync_IgnoresOlderModSeq_ReplacesNewerModSeq()
        => await ModSeqScenario(await this.OpenStoreAsync().ConfigureAwait(true)).ConfigureAwait(true);

    [Fact]
    public async Task LoadMessagesAsync_ReturnsNewestLimitAscending_AndSkipsExpired()
    {
        FakeTimeProvider time = new(s_t0);
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync(time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        List<StoredMessage> rows = [];
        for (int seq = 1; seq <= 10; seq++)
        {
            long expires = seq == 9 ? s_t0.AddSeconds(-1).ToUnixTimeMilliseconds() : seq == 8 ? s_t0.AddHours(1).ToUnixTimeMilliseconds() : 0;
            rows.Add(new StoredMessage(Message(room, seq, "m" + seq), seq, expires));
        }

        await store.UpsertMessagesAsync(room, rows).ConfigureAwait(true);
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 3).ConfigureAwait(true);
        Assert.Equal([7L, 8L, 10L], loaded.Select(static m => m.RoomSeq));

        time.Advance(TimeSpan.FromHours(2));
        loaded = await store.LoadMessagesAsync(room, 3).ConfigureAwait(true);
        Assert.Equal([6L, 7L, 10L], loaded.Select(static m => m.RoomSeq));
    }

    [Fact]
    public async Task ApplyRoomSyncAsync_Replace_DropsPreviousRows()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 1, "old"), 1, 0)]).ConfigureAwait(true);
        await store.ApplyRoomSyncAsync(room, [new StoredMessage(Message(room, 2, "new"), 2, 0)], replaceRoomMessages: true).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(room, 50).ConfigureAwait(true);
        Assert.Equal(["new"], loaded.Select(static m => m.Body));
    }

    [Fact]
    public async Task RoomCursor_IsMonotonic()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        Assert.Equal(0L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        await store.SeedCursorAsync(room, 10).ConfigureAwait(true);
        await store.SeedCursorAsync(room, 5).ConfigureAwait(true);
        Assert.Equal(10L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Drafts_SaveLoadAndDeleteOnEmpty()
        => await DraftScenario(await this.OpenStoreAsync().ConfigureAwait(true)).ConfigureAwait(true);

    [Fact]
    public async Task SavedAttachmentPaths_RoundTrip()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        Guid message = Guid.NewGuid();
        await store.SetSavedAttachmentPathAsync(message, "/tmp/a.png").ConfigureAwait(true);
        await store.SetSavedAttachmentPathAsync(message, "/tmp/b.png").ConfigureAwait(true);
        IReadOnlyDictionary<Guid, string> loaded = await store.LoadSavedAttachmentPathsAsync().ConfigureAwait(true);
        Assert.Equal("/tmp/b.png", Assert.Single(loaded).Value);
    }

    [Fact]
    public async Task ReopenAfterDispose_DataSurvives()
    {
        Guid room = Guid.NewGuid();
        Guid member = Guid.NewGuid();
        Guid message = Guid.NewGuid();
        ConversationRoomItem roomItem = Room("kept", s_t0) with { RoomId = room };
        ConversationLabelItem label = new() { LabelId = Guid.NewGuid(), Name = "vip", RoomIds = [room] };
        ConversationMemberItem memberItem = new() { MemberId = member, DisplayName = "An" };
        RoomDraftState draft = new("hello", new QuoteReplyPreview(message, "Binh", "snippet"), ComposerMode.PublicReply);

        SqliteLocalWorkspaceStore first = await this.OpenStoreAsync().ConfigureAwait(true);
        await first.UpsertRoomAsync(roomItem).ConfigureAwait(true);
        await first.UpsertMessagesAsync(room, [new StoredMessage(Message(room, 1, "hi") with { MessageId = message }, 3, 0)]).ConfigureAwait(true);
        await first.ReplaceMembersAsync(room, [memberItem]).ConfigureAwait(true);
        await first.ReplaceLabelsAsync([label]).ConfigureAwait(true);
        await first.SaveDraftAsync(room, draft).ConfigureAwait(true);
        await first.SetSavedAttachmentPathAsync(message, "/tmp/x").ConfigureAwait(true);
        await first.SeedCursorAsync(room, 42).ConfigureAwait(true);
        await first.DisposeAsync().ConfigureAwait(true);

        SqliteLocalWorkspaceStore second = await this.OpenStoreAsync().ConfigureAwait(true);
        ConversationRoomItem loadedRoom = Assert.Single(await second.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Equal(roomItem with { AssigneeMemberIds = [] }, loadedRoom with { AssigneeMemberIds = [] });
        Assert.Empty(loadedRoom.AssigneeMemberIds);
        Assert.Equal("hi", Assert.Single(await second.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Body);
        Assert.Equal(memberItem, Assert.Single(await second.LoadMembersAsync(room).ConfigureAwait(true)));
        ConversationLabelItem loadedLabel = Assert.Single(await second.LoadLabelsAsync().ConfigureAwait(true));
        Assert.Equal(label.Name, loadedLabel.Name);
        Assert.Equal([room], loadedLabel.RoomIds);
        RoomDraftState loadedDraft = (await second.LoadDraftsAsync().ConfigureAwait(true))[room];
        Assert.Equal(draft, loadedDraft);
        Assert.Equal("/tmp/x", (await second.LoadSavedAttachmentPathsAsync().ConfigureAwait(true))[message]);
        Assert.Equal(42L, await second.GetHighestModSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task UnixFileModes_AreOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = await this.OpenStoreAsync().ConfigureAwait(true);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.GetDirectoryName(this.DbPath)!));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(this.DbPath));
    }

    [Fact]
    public async Task LoadMessages_UsesRoomSeqIndex_AndReturnsOnlyTheNewestRowsOfTheRoom()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        List<ConversationRoomItem> rooms = [.. Enumerable.Range(0, 3).Select(i => Room("room" + i, s_t0.AddMinutes(i)))];
        await store.ReplaceRoomsAsync(rooms).ConfigureAwait(true);
        foreach (ConversationRoomItem room in rooms)
        {
            await store.UpsertMessagesAsync(
                room.RoomId,
                [.. Enumerable.Range(1, 500).Select(i => new StoredMessage(Message(room.RoomId, i, "message " + i), i, 0))]).ConfigureAwait(true);
        }

        Guid roomA = rooms[0].RoomId;
        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(roomA, 50).ConfigureAwait(true);

        Assert.Equal(50, loaded.Count);
        Assert.Equal(Enumerable.Range(451, 50).Select(i => (long)i), loaded.Select(m => m.RoomSeq));
        Assert.All(loaded, m => Assert.Equal(roomA, m.RoomId));

        using SqliteConnection connection = new("Data Source=" + this.DbPath + ";Mode=ReadOnly;Pooling=False");
        await connection.OpenAsync().ConfigureAwait(true);

        using (SqliteCommand indexCount = connection.CreateCommand())
        {
            indexCount.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='index' AND name='ix_messages_room_seq'";
            Assert.Equal(1L, Convert.ToInt64(await indexCount.ExecuteScalarAsync().ConfigureAwait(true), CultureInfo.InvariantCulture));
        }

        // The SQL below is duplicated on purpose from SqliteLocalWorkspaceStore.cs:404-409 (LoadMessagesAsync);
        // a change to the production query must update this test.
        using SqliteCommand plan = connection.CreateCommand();
        plan.CommandText =
            """
            EXPLAIN QUERY PLAN
            SELECT payload FROM messages
            WHERE room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
            ORDER BY room_seq DESC LIMIT $limit
            """;
        _ = plan.Parameters.AddWithValue("$room", roomA.ToString("D", CultureInfo.InvariantCulture));
        _ = plan.Parameters.AddWithValue("$now", s_t0.ToUnixTimeMilliseconds());
        _ = plan.Parameters.AddWithValue("$limit", 50);
        List<string> details = [];
        using (SqliteDataReader reader = await plan.ExecuteReaderAsync().ConfigureAwait(true))
        {
            while (await reader.ReadAsync().ConfigureAwait(true))
            {
                details.Add(reader.GetString(3));
            }
        }

        string planText = string.Join(" | ", details);
        Assert.Contains("ix_messages_room_seq", planText, StringComparison.Ordinal);
        Assert.DoesNotContain("SCAN messages", planText, StringComparison.Ordinal);
        Assert.DoesNotContain("USE TEMP B-TREE FOR ORDER BY", planText, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Perf")]
    public async Task WarmLoad_200Rooms_200Messages_CompletesWithinGenerousBudget()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        List<ConversationRoomItem> rooms = [.. Enumerable.Range(0, 200).Select(i => Room("room" + i, s_t0.AddMinutes(i)))];
        await store.ReplaceRoomsAsync(rooms).ConfigureAwait(true);
        Guid roomId = rooms[0].RoomId;
        await store.UpsertMessagesAsync(roomId, [.. Enumerable.Range(1, 200).Select(i => new StoredMessage(Message(roomId, i, "message " + i), i, 0))]).ConfigureAwait(true);

        for (int warm = 0; warm < 3; warm++)
        {
            _ = await store.LoadRoomsAsync().ConfigureAwait(true);
            _ = await store.LoadMessagesAsync(roomId, 200).ConfigureAwait(true);
        }

        List<double> samples = [];
        for (int run = 0; run < 31; run++)
        {
            long start = Stopwatch.GetTimestamp();
            IReadOnlyList<ConversationRoomItem> loadedRooms = await store.LoadRoomsAsync().ConfigureAwait(true);
            IReadOnlyList<ChatMessageItem> loadedMessages = await store.LoadMessagesAsync(roomId, 200).ConfigureAwait(true);
            samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Assert.Equal(200, loadedRooms.Count);
            Assert.Equal(200, loadedMessages.Count);
            Assert.Equal(1, loadedMessages[0].RoomSeq);
            Assert.Equal(200, loadedMessages[^1].RoomSeq);
        }

        samples.Sort();
        double median = samples[15];
        Assert.True(median < WarmLoadMedianBudgetMs, "median warm load was " + median.ToString("F2", CultureInfo.InvariantCulture) + " ms");
    }

    [Fact]
    public async Task InMemoryLocalWorkspaceStore_MatchesSqliteSemantics()
    {
        await ModSeqScenario(this.NewMemoryStore()).ConfigureAwait(true);
        await DraftScenario(this.NewMemoryStore()).ConfigureAwait(true);
        await Cascade(this.NewMemoryStore()).ConfigureAwait(true);
    }

    [Fact]
    public async Task AttachmentImageBytes_AreNotPersisted()
    {
        SqliteLocalWorkspaceStore store = await this.OpenStoreAsync().ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        ChatMessageItem withImage = Message(room, 1, "pic") with
        {
            Attachment = ChatAttachmentPreview.Create(Guid.NewGuid(), "a.png", "image/png", 3, [9, 9, 9]),
        };
        await store.UpsertMessagesAsync(room, [new StoredMessage(withImage, 1, 0)]).ConfigureAwait(true);

        ChatMessageItem loaded = Assert.Single(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true));
        Assert.Null(loaded.Attachment!.ImageBytes);
        Assert.Equal("a.png", loaded.Attachment.FileName);
        Assert.DoesNotContain("ImageBytes", AllPayloads(this.DbPath, "messages"), StringComparison.Ordinal);
    }

    private static async Task ModSeqScenario(ILocalWorkspaceStore store)
    {
        {
            Guid room = Guid.NewGuid();
            ChatMessageItem v7 = Message(room, 1, "seven");
            ChatMessageItem v5 = v7 with { Body = "five" };
            await store.UpsertMessagesAsync(room, [new StoredMessage(v7, 7, 0)]).ConfigureAwait(true);
            await store.UpsertMessagesAsync(room, [new StoredMessage(v5, 5, 0)]).ConfigureAwait(true);
            Assert.Equal("seven", Assert.Single(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Body);

            await store.UpsertMessagesAsync(room, [new StoredMessage(v5 with { Body = "eight" }, 8, 0)]).ConfigureAwait(true);
            Assert.Equal("eight", Assert.Single(await store.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Body);

            await store.SeedCursorAsync(room, 10).ConfigureAwait(true);
            await store.SeedCursorAsync(room, 5).ConfigureAwait(true);
            Assert.Equal(10L, await store.GetHighestModSeqAsync(room).ConfigureAwait(true));
        }
    }

    private static async Task DraftScenario(ILocalWorkspaceStore store)
    {
        {
            Guid room = Guid.NewGuid();
            RoomDraftState draft = new("typing", null, ComposerMode.PublicReply);
            await store.SaveDraftAsync(room, draft).ConfigureAwait(true);
            Assert.Equal(draft, (await store.LoadDraftsAsync().ConfigureAwait(true))[room]);

            await store.SaveDraftAsync(room, new RoomDraftState("   ", null, ComposerMode.PublicReply)).ConfigureAwait(true);
            Assert.Empty(await store.LoadDraftsAsync().ConfigureAwait(true));

            await store.SaveDraftAsync(room, draft).ConfigureAwait(true);
            await store.SaveDraftAsync(room, null).ConfigureAwait(true);
            Assert.Empty(await store.LoadDraftsAsync().ConfigureAwait(true));
        }
    }

    private static async Task Cascade(ILocalWorkspaceStore store)
    {
        {
            ConversationRoomItem keep = Room("keep", s_t0);
            ConversationRoomItem drop = Room("drop", s_t0.AddMinutes(1));
            await store.ReplaceRoomsAsync([keep, drop]).ConfigureAwait(true);
            foreach (ConversationRoomItem room in new[] { keep, drop })
            {
                await store.UpsertMessagesAsync(room.RoomId, [new StoredMessage(Message(room.RoomId, 1, "m"), 1, 0)]).ConfigureAwait(true);
                await store.ReplaceMembersAsync(room.RoomId, [new ConversationMemberItem { MemberId = Guid.NewGuid(), DisplayName = "x" }]).ConfigureAwait(true);
                await store.SaveDraftAsync(room.RoomId, new RoomDraftState("d", null, ComposerMode.PublicReply)).ConfigureAwait(true);
                await store.SeedCursorAsync(room.RoomId, 9).ConfigureAwait(true);
            }

            await store.ReplaceRoomsAsync([keep]).ConfigureAwait(true);

            Assert.Equal(keep.RoomId, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).RoomId);
            Assert.Empty(await store.LoadMessagesAsync(drop.RoomId, 10).ConfigureAwait(true));
            Assert.Empty(await store.LoadMembersAsync(drop.RoomId).ConfigureAwait(true));
            Assert.Equal(0L, await store.GetHighestModSeqAsync(drop.RoomId).ConfigureAwait(true));
            Assert.DoesNotContain(drop.RoomId, (await store.LoadDraftsAsync().ConfigureAwait(true)).Keys);

            _ = Assert.Single(await store.LoadMessagesAsync(keep.RoomId, 10).ConfigureAwait(true));
            _ = Assert.Single(await store.LoadMembersAsync(keep.RoomId).ConfigureAwait(true));
            Assert.Equal(9L, await store.GetHighestModSeqAsync(keep.RoomId).ConfigureAwait(true));
            Assert.Contains(keep.RoomId, (await store.LoadDraftsAsync().ConfigureAwait(true)).Keys);
        }
    }

    private static ConversationRoomItem Room(string title, DateTimeOffset lastActivity) => new()
    {
        RoomId = Guid.NewGuid(),
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = title,
        LastActivityAtUtc = lastActivity,
    };

    private async Task<ILocalWorkspaceStore> OpenKindAsync(bool sqlite, TimeProvider time)
    {
        if (sqlite)
        {
            return await this.OpenStoreAsync(time).ConfigureAwait(true);
        }

        InMemoryLocalWorkspaceStore memory = new(time: time);
        this._stores.Add(memory);
        return memory;
    }

    private static Task SeedAsync(ILocalWorkspaceStore store, Guid room, params (long Seq, long Expires)[] rows)
        => store.UpsertMessagesAsync(room, [.. rows.Select(static r => new StoredMessage(Message(Guid.Empty, r.Seq, "m" + r.Seq) with { MessageId = Guid.NewGuid() }, r.Seq + 1, r.Expires))]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetHighestRoomSeqAsync_NoRows_ReturnsNullForBothStores(bool sqlite)
    {
        FakeTimeProvider time = new(s_t0);
        ILocalWorkspaceStore store = await this.OpenKindAsync(sqlite, time).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        Assert.Null(await store.GetHighestRoomSeqAsync(room).ConfigureAwait(true));

        await SeedAsync(store, room, (4, 0)).ConfigureAwait(true);
        Assert.Equal(4L, await store.GetHighestRoomSeqAsync(room).ConfigureAwait(true));
        await store.RemoveRoomAsync(room).ConfigureAwait(true);
        Assert.Null(await store.GetHighestRoomSeqAsync(room).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetHighestRoomSeqAsync_UnorderedRows_ReturnsTheMaximumRoomSeq(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenKindAsync(sqlite, new FakeTimeProvider(s_t0)).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await SeedAsync(store, room, (3, 0), (1, 0), (7, 0)).ConfigureAwait(true);
        Assert.Equal(7L, await store.GetHighestRoomSeqAsync(room).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetHighestRoomSeqAsync_AllZeroSeqs_ReturnsZeroNotNull(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenKindAsync(sqlite, new FakeTimeProvider(s_t0)).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await SeedAsync(store, room, (0, 0), (0, 0)).ConfigureAwait(true);
        Assert.Equal(0L, await store.GetHighestRoomSeqAsync(room).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetHighestRoomSeqAsync_ExpiredTopRow_IsIgnored(bool sqlite)
    {
        FakeTimeProvider time = new(s_t0);
        ILocalWorkspaceStore store = await this.OpenKindAsync(sqlite, time).ConfigureAwait(true);
        long expired = s_t0.AddSeconds(-1).ToUnixTimeMilliseconds();
        Guid room = Guid.NewGuid();
        await SeedAsync(store, room, (9, expired), (5, 0)).ConfigureAwait(true);
        Assert.Equal(5L, await store.GetHighestRoomSeqAsync(room).ConfigureAwait(true));

        Guid allExpired = Guid.NewGuid();
        await SeedAsync(store, allExpired, (9, expired), (5, expired)).ConfigureAwait(true);
        Assert.Null(await store.GetHighestRoomSeqAsync(allExpired).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetHighestRoomSeqAsync_OtherRoomRows_DoNotLeak(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenKindAsync(sqlite, new FakeTimeProvider(s_t0)).ConfigureAwait(true);
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        await SeedAsync(store, a, (4, 0)).ConfigureAwait(true);
        await SeedAsync(store, b, (99, 0)).ConfigureAwait(true);
        Assert.Equal(4L, await store.GetHighestRoomSeqAsync(a).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetHighestRoomSeqAsync_AgreesWithLoadMessages_ForBothStores(bool sqlite)
    {
        FakeTimeProvider time = new(s_t0);
        ILocalWorkspaceStore store = await this.OpenKindAsync(sqlite, time).ConfigureAwait(true);
        long expired = s_t0.AddSeconds(-1).ToUnixTimeMilliseconds();
        Guid room = Guid.NewGuid();
        Guid empty = Guid.NewGuid();
        await SeedAsync(store, room, (2, 0), (12, expired), (8, 0), (6, 0)).ConfigureAwait(true);

        foreach (Guid id in new[] { room, empty })
        {
            IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(id, 200).ConfigureAwait(true);
            long? expectedMax = loaded.Count == 0 ? null : loaded.Max(static m => m.RoomSeq);
            Assert.Equal(expectedMax, await store.GetHighestRoomSeqAsync(id).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task GetHighestRoomSeqAsync_SqliteQueryUsesRoomSeqIndex()
    {
        _ = await this.OpenStoreAsync().ConfigureAwait(true);
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText =
            """
            EXPLAIN QUERY PLAN SELECT room_seq FROM messages
            WHERE room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
            ORDER BY room_seq DESC LIMIT 1
            """;
        _ = cmd.Parameters.AddWithValue("$room", Guid.Empty.ToString("D"));
        _ = cmd.Parameters.AddWithValue("$now", 0L);
        List<string> details = [];
        using SqliteDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
        while (await reader.ReadAsync().ConfigureAwait(true))
        {
            details.Add(reader.GetString(3));
        }

        Assert.Contains(details, d => d.Contains("ix_messages_room_seq", StringComparison.Ordinal));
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

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return (long)cmd.ExecuteScalar()!;
    }

    private static string AllPayloads(string dbPath, string table)
    {
        using SqliteConnection raw = new($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = $"SELECT payload FROM {table}";
        using SqliteDataReader reader = cmd.ExecuteReader();
        System.Text.StringBuilder sb = new();
        while (reader.Read())
        {
            _ = sb.Append(reader.GetString(0));
        }

        return sb.ToString();
    }
}
