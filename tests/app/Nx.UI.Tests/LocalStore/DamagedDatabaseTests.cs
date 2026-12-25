// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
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

        _ = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(() => this.OpenAsync(null)).ConfigureAwait(true);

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

    private static byte[]? Key(bool encrypted) => encrypted ? [.. Enumerable.Repeat((byte)5, 32)] : null;

    private static void Run(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        _ = command.ExecuteNonQuery();
    }

    private Task<SqliteLocalWorkspaceStore> OpenAsync(byte[]? key)
        => SqliteLocalWorkspaceStore.OpenAsync(Scope, this.FilePath, databaseKey: key);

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
                },
                i,
                4_000_000_000_000));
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
