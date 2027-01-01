// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>A damaged database is set aside for a new one that keeps the drafts and unsent messages.</summary>
public sealed class DamagedDatabaseTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
    private const int PageSize = 4096;

    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("nx-damaged-");

    private string FilePath => Path.Combine(_directory.FullName, "workspace.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _directory.Delete(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DamageMetAtOpen_GivesANewStore_WithTheDraftAndTheUnsentMessage(bool encrypted)
    {
        byte[]? key = Key(encrypted);
        await this.SeedAsync(key).ConfigureAwait(true);
        // The purge at open reads this index.
        await this.DamageAsync(key, "ix_messages_expiry").ConfigureAwait(true);

        SqliteLocalWorkspaceStore store = await this.OpenAsync(key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await this.AssertReplacedAsync(store).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DamageMetWhileRunning_IsReplacedAtTheNextOpen(bool encrypted)
    {
        byte[]? key = Key(encrypted);
        await this.SeedAsync(key).ConfigureAwait(true);
        await this.DamageAsync(key, "messages").ConfigureAwait(true);
        SqliteLocalWorkspaceStore running = await this.OpenAsync(key).ConfigureAwait(true);
        await using (running.ConfigureAwait(true))
        {
            SqliteException damage = await Assert.ThrowsAsync<SqliteException>(() => running.LoadMessagesAsync(s_room, 500)).ConfigureAwait(true);
            Assert.Equal(11, damage.SqliteErrorCode);
            Assert.Empty(this.SetAside());
        }

        SqliteLocalWorkspaceStore store = await this.OpenAsync(key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await this.AssertReplacedAsync(store).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ADamagedRow_DoesNotLoseTheOthers_AndOnlyTheNewestSetAsideFileStays()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        await this.SqlAsync(null, $"INSERT INTO drafts(room_id, payload) VALUES('{Guid.CreateVersion7():D}', 'not json')").ConfigureAwait(true);
        string older = this.FilePath + ".unreadable-1";
        await File.WriteAllTextAsync(older, "older").ConfigureAwait(true);
        await this.DamageAsync(null, "ix_messages_expiry").ConfigureAwait(true);

        SqliteLocalWorkspaceStore store = await this.OpenAsync(null).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await this.AssertReplacedAsync(store).ConfigureAwait(true);
        }

        Assert.False(File.Exists(older));
    }

    [Fact]
    public async Task ALockedDatabase_IsNotSetAside()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);
        SqliteConnection other = await this.ConnectAsync(null).ConfigureAwait(true);
        await using (other.ConfigureAwait(true))
        {
            Run(other, "BEGIN IMMEDIATE");

            Assert.False(await LocalStoreRecovery.TryReplaceAsync(this.FilePath, null, CancellationToken.None).ConfigureAwait(true));
        }

        Assert.Empty(this.SetAside());
    }

    // The new file cannot be written where a directory stands, as it cannot on a full disk.
    [Fact]
    public async Task WhereTheNewFileCannotBeWritten_TheOldOneStays()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);
        _ = Directory.CreateDirectory(this.FilePath + ".new");

        SqliteLocalWorkspaceStore store = await this.OpenAsync(null).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            Assert.NotEmpty(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
        }

        Assert.Empty(this.SetAside());
    }

    [Fact]
    public async Task ADatabaseOfANewerVersion_IsNotSetAside()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        await this.SqlAsync(null, "PRAGMA user_version = 99").ConfigureAwait(true);
        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(this.OpenAndCloseAsync).ConfigureAwait(true);

        Assert.Empty(this.SetAside());
    }

    [Fact]
    public async Task AReplacementCutShort_IsFinished()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        File.Move(this.FilePath, this.FilePath + ".new");

        SqliteLocalWorkspaceStore store = await this.OpenAsync(null).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            _ = Assert.Single(await store.LoadDraftsAsync().ConfigureAwait(true));
        }

        Assert.False(File.Exists(this.FilePath + ".damaged"));
    }

    // The renames of a swap, in order: the database, its WAL, its shared memory; then the new file moves in.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ASwapCutShortAfterAnyRename_NeverReadsTheOldWalIntoTheNewFile(int renamed)
    {
        await this.OldAndNewAsync().ConfigureAwait(true);
        string[] sides = [string.Empty, "-wal", "-shm"];
        for (int i = 0; i < renamed; i++)
        {
            File.Move(this.FilePath + sides[i], this.FilePath + ".unreadable-7" + sides[i]);
        }

        // With nothing renamed yet the new file is built again, from the old one.
        string expected = renamed == 0 ? "cu" : "moi";
        Assert.Equal(expected, await this.DraftAsync().ConfigureAwait(true));
        string[] aside = [.. this.SetAside().Order(StringComparer.Ordinal)];
        Assert.Equal(expected, await this.DraftAsync().ConfigureAwait(true));

        Assert.False(File.Exists(this.FilePath + ".damaged"));
        Assert.False(File.Exists(this.FilePath + ".new"));
        Assert.Equal(aside, this.SetAside().Order(StringComparer.Ordinal));
        if (renamed > 0)
        {
            // Read before the swap goes on, the old WAL is checkpointed away; left behind by a cut, it is kept.
            Assert.Contains(aside, static f => f.EndsWith("-wal", StringComparison.Ordinal));
        }
    }

    // The database is set aside already and a directory stands where its WAL would go.
    [Fact]
    public async Task AWalThatWillNotMove_KeepsTheOldOnesApart_AndTheNextOpenGoesOn()
    {
        await this.OldAndNewAsync().ConfigureAwait(true);
        File.Move(this.FilePath, this.FilePath + ".unreadable-7000");
        DirectoryInfo blocker = Directory.CreateDirectory(this.FilePath + ".unreadable-7000-wal");

        Exception? failed = await Record.ExceptionAsync(this.OpenAndCloseAsync).ConfigureAwait(true);

        Assert.True(failed is IOException or UnauthorizedAccessException);
        Assert.False(File.Exists(this.FilePath));
        Assert.True(File.Exists(this.FilePath + ".new"));
        blocker.Delete();
        Assert.Equal("moi", await this.DraftAsync().ConfigureAwait(true));
        Assert.True(File.Exists(this.FilePath + ".unreadable-7000-wal"));
        Assert.False(File.Exists(this.FilePath + ".damaged"));
    }

    [Fact]
    public async Task ADatabaseThatWillNotMove_Stays_AndTheNextOpenReplacesIt()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);
        FakeTimeProvider time = new(DateTimeOffset.FromUnixTimeMilliseconds(7_000));
        DirectoryInfo blocker = Directory.CreateDirectory(this.FilePath + ".unreadable-7000");

        Assert.False(await LocalStoreRecovery.TryReplaceAsync(this.FilePath, null, CancellationToken.None, time).ConfigureAwait(true));

        Assert.True(File.Exists(this.FilePath));
        Assert.Empty(this.SetAside());
        blocker.Delete();
        Assert.Equal("nhap", await this.DraftAsync().ConfigureAwait(true));
        Assert.NotEmpty(this.SetAside());
    }

    // Windows cannot rename a database that is open; elsewhere it can. Either way nothing is lost.
    [Fact]
    public async Task ADatabaseHeldOpen_IsReplacedOnlyWhereItCanBeRenamed()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);
        SqliteConnection holder = await this.ConnectAsync(null).ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            Run(holder, "SELECT count(*) FROM drafts");

            bool replaced = await LocalStoreRecovery.TryReplaceAsync(this.FilePath, null, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal(!OperatingSystem.IsWindows(), replaced);
            Assert.Equal(replaced, this.SetAside().Length > 0);
            Assert.True(File.Exists(this.FilePath));
            using SqliteCommand count = holder.CreateCommand();
            count.CommandText = "SELECT count(*) FROM drafts";
            Assert.Equal(1L, await count.ExecuteScalarAsync().ConfigureAwait(true));
        }

        Assert.Equal("nhap", await this.DraftAsync().ConfigureAwait(true));
        Assert.NotEmpty(this.SetAside());
        Assert.False(File.Exists(this.FilePath + ".damaged"));
    }

    [Fact]
    public async Task DamageFarIntoTheDrafts_KeepsTheOnesListedFromTheOtherEnd()
    {
        SqliteLocalWorkspaceStore seeded = await this.OpenAsync(null).ConfigureAwait(true);
        List<Guid> rooms = [.. Enumerable.Range(0, 200).Select(static _ => Guid.CreateVersion7()).OrderBy(static id => id.ToString("D"), StringComparer.Ordinal)];
        await using (seeded.ConfigureAwait(true))
        {
            foreach (Guid room in rooms)
            {
                await seeded.SaveDraftAsync(room, new RoomDraftState(new string('n', 400), null, ComposerMode.PublicReply)).ConfigureAwait(true);
            }
        }

        await this.DamageFirstLeafAsync("drafts").ConfigureAwait(true);
        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);

        SqliteLocalWorkspaceStore store = await this.OpenAsync(null).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            IReadOnlyDictionary<Guid, RoomDraftState> drafts = await store.LoadDraftsAsync().ConfigureAwait(true);
            Assert.InRange(drafts.Count, 1, rooms.Count - 1);
            Assert.Contains(rooms[^1], drafts.Keys);
        }
    }

    [Fact]
    public async Task APlainDamagedFile_IsReadThoughTheStoreNowHasAKey()
    {
        await this.SeedAsync(null).ConfigureAwait(true);
        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);

        SqliteLocalWorkspaceStore store = await this.OpenAsync(Key(true)).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await this.AssertReplacedAsync(store).ConfigureAwait(true);
        }
    }

    private static byte[]? Key(bool encrypted) => encrypted ? [.. Enumerable.Repeat((byte)5, 32)] : null;

    private static void Run(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        _ = command.ExecuteNonQuery();
    }

    private Task<SqliteLocalWorkspaceStore> OpenAsync(byte[]? key)
        => SqliteLocalWorkspaceStore.OpenAsync(Scope, this.FilePath, databaseKey: key);

    // For an open that is expected to fail: a store it gives all the same is closed, so that its files can be removed.
    private async Task OpenAndCloseAsync()
    {
        SqliteLocalWorkspaceStore store = await this.OpenAsync(null).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
    }

    private string[] SetAside() => Directory.GetFiles(_directory.FullName, "workspace.db.unreadable-*");

    private async Task SeedAsync(byte[]? key)
    {
        SqliteLocalWorkspaceStore store = await this.OpenAsync(key).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = store.ConfigureAwait(true);
        List<StoredMessage> messages = [];
        for (int i = 1; i <= 200; i++)
        {
            messages.Add(new StoredMessage(
                new ChatMessageItem
                {
                    MessageId = Guid.CreateVersion7(),
                    RoomId = s_room,
                    RoomSeq = i,
                    SenderId = Guid.CreateVersion7(),
                    SenderName = "An",
                    Body = new string('b', 500),
                    CreatedAtUtc = DateTimeOffset.UnixEpoch,
                }.EndingAt(4_000_000_000_000),
                i));
        }

        await store.UpsertMessagesAsync(s_room, messages).ConfigureAwait(true);
        await store.SaveDraftAsync(s_room, new RoomDraftState("nhap", null, ComposerMode.PublicReply)).ConfigureAwait(true);
        Guid client = Guid.CreateVersion7();
        await store.SaveKeptMessageAsync(new KeptMessage(
            new OutgoingMessage(s_room, client, "chua gui")
            {
                File = new PickedMediaFile { FileName = "a.bin", ContentType = "application/octet-stream", Data = [1, 2, 3] },
            },
            new ChatMessageItem { MessageId = client, RoomId = s_room, RoomSeq = 0, SenderId = Guid.CreateVersion7(), SenderName = "An", Body = "chua gui", CreatedAtUtc = DateTimeOffset.UnixEpoch },
            1)).ConfigureAwait(true);
    }

    // A damaged store as a crash leaves it, its draft "cu" only in the WAL, and beside it the new file, draft "moi".
    private async Task OldAndNewAsync()
    {
        Dictionary<string, byte[]> old = [];
        SqliteLocalWorkspaceStore store = await this.OpenAsync(null).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.SaveDraftAsync(s_room, new RoomDraftState("cu", null, ComposerMode.PublicReply)).ConfigureAwait(true);
            foreach (string side in (string[])[string.Empty, "-wal", "-shm"])
            {
                using FileStream from = new(this.FilePath + side, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using MemoryStream bytes = new();
                await from.CopyToAsync(bytes).ConfigureAwait(true);
                old[side] = bytes.ToArray();
            }
        }

        SqliteLocalWorkspaceStore fresh = await SqliteLocalWorkspaceStore.OpenAsync(Scope, this.FilePath + ".new").ConfigureAwait(true);
        await using (fresh.ConfigureAwait(true))
        {
            await fresh.SaveDraftAsync(s_room, new RoomDraftState("moi", null, ComposerMode.PublicReply)).ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        foreach ((string side, byte[] bytes) in old)
        {
            await File.WriteAllBytesAsync(this.FilePath + side, bytes).ConfigureAwait(true);
        }

        await File.WriteAllTextAsync(this.FilePath + ".damaged", string.Empty).ConfigureAwait(true);
    }

    private async Task<string> DraftAsync()
    {
        SqliteLocalWorkspaceStore store = await this.OpenAsync(null).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            return Assert.Single(await store.LoadDraftsAsync().ConfigureAwait(true)).Value.Text;
        }
    }

    // Overwrites the leaf page that holds the lowest keys of a table without rowid.
    private async Task DamageFirstLeafAsync(string name)
    {
        long root;
        SqliteConnection connection = await this.ConnectAsync(null).ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            Run(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT rootpage FROM sqlite_master WHERE name = '" + name + "'";
            root = Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(true), CultureInfo.InvariantCulture);
        }

        byte[] file = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        int page = (int)(root - 1) * PageSize;
        // An interior page of an index tree: its first cell starts with the number of its left child.
        Assert.Equal(2, file[page]);
        int cell = page + BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(page + 12));
        int leaf = (int)(BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(cell)) - 1) * PageSize;
        file.AsSpan(leaf, 200).Fill(0xA7);
        await File.WriteAllBytesAsync(this.FilePath, file).ConfigureAwait(true);
    }

    private async Task<SqliteConnection> ConnectAsync(byte[]? key)
    {
        SqliteConnection connection = new("Data Source=" + this.FilePath + ";Pooling=False");
        await connection.OpenAsync().ConfigureAwait(true);
        if (key is not null)
        {
            Run(connection, "PRAGMA hexkey = '" + Convert.ToHexString(key) + "'");
        }

        return connection;
    }

    private async Task SqlAsync(byte[]? key, string sql)
    {
        SqliteConnection connection = await this.ConnectAsync(key).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = connection.ConfigureAwait(true);
        Run(connection, sql);
    }

    // Overwrites a part of the root page of a table or index.
    private async Task DamageAsync(byte[]? key, string name)
    {
        long page;
        SqliteConnection connection = await this.ConnectAsync(key).ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            Run(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT rootpage FROM sqlite_master WHERE name = '" + name + "'";
            page = Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(true), CultureInfo.InvariantCulture);
        }

        using FileStream file = new(this.FilePath, FileMode.Open, FileAccess.Write);
        file.Position = (page - 1) * PageSize;
        file.Write([.. Enumerable.Repeat((byte)0xA7, 200)]);
    }

    private async Task AssertReplacedAsync(SqliteLocalWorkspaceStore store)
    {
        Assert.Equal("nhap", Assert.Single(await store.LoadDraftsAsync().ConfigureAwait(true)).Value.Text);
        KeptMessage kept = Assert.Single(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
        Assert.Equal("chua gui", kept.Message.Body);
        Assert.Equal([1, 2, 3], kept.Message.File!.Data);
        Assert.Empty(await store.LoadMessagesAsync(s_room, 500).ConfigureAwait(true));
        _ = Assert.Single(this.SetAside(), static f => !f.EndsWith("-wal", StringComparison.Ordinal) && !f.EndsWith("-shm", StringComparison.Ordinal));
        Assert.False(File.Exists(this.FilePath + ".damaged"));
    }
}
