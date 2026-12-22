// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

[Collection("Headless")]
public sealed class LocalStoreMigrationTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly string[] s_twoSteps =
    [
        LocalStoreSchema.Steps[0],
        "ALTER TABLE messages ADD COLUMN test_flag INTEGER NOT NULL DEFAULT 7; CREATE TABLE test_added(id INTEGER PRIMARY KEY);",
    ];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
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

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Migrator_V1Database_MigratesThroughTestOnlyStep_PreservesRows()
    {
        await this.CreateDatabaseAsync(downgradeToV1: true).ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        await LocalStoreMigrator.MigrateAsync(raw, s_twoSteps, default).ConfigureAwait(true);

        Assert.Equal(2L, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(7L, Scalar(raw, "SELECT test_flag FROM messages"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='test_added'"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM rooms"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM messages"));
        Assert.Equal(LocalStoreSchema.CurrentVersion, LocalStoreSchema.Steps.Count);
    }

    [Fact]
    public async Task Migrator_V1Database_MigratesToCurrent_AddsExpiryIndexAndSavedRoomAndKeepsRows()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.DbPath)!);
        _ = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(this._dir, "init.db")).ConfigureAwait(true); // initializes the SQLitePCL provider
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWriteCreate;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        await LocalStoreMigrator.MigrateAsync(raw, [LocalStoreSchema.V1], default).ConfigureAwait(true);
        Exec(raw, "INSERT INTO rooms(room_id, sort_key, payload) VALUES('r1', 1, '{}')");
        Exec(raw, "INSERT INTO messages(message_id, room_id, room_seq, mod_seq, expires_at_unix_ms, payload) VALUES('m1', 'r1', 1, 1, 5, '{}')");
        Assert.Equal(1L, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(0L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='ix_messages_expiry'"));

        Exec(raw, "INSERT INTO saved_attachments(message_id, local_path) VALUES('m1', '/tmp/x')");

        await LocalStoreMigrator.MigrateAsync(raw, LocalStoreSchema.Steps, default).ConfigureAwait(true);

        Assert.Equal(LocalStoreSchema.CurrentVersion, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM saved_attachments WHERE room_id IS NULL AND local_path = '/tmp/x'"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='ix_messages_expiry'"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM rooms"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM messages"));
    }

    [Fact]
    public async Task Migrator_V3Database_DropsCachedChannelMessagesOnly()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.DbPath)!);
        _ = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(this._dir, "init.db")).ConfigureAwait(true); // initializes the SQLitePCL provider
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWriteCreate;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        await LocalStoreMigrator.MigrateAsync(raw, [LocalStoreSchema.V1, LocalStoreSchema.V2, LocalStoreSchema.V3], default).ConfigureAwait(true);
        Exec(raw, "INSERT INTO rooms(room_id, sort_key, payload) VALUES('chat', 1, '{\"Section\":0}'), ('channel', 2, '{\"Section\":1}')");
        Exec(raw, "INSERT INTO messages(message_id, room_id, room_seq, mod_seq, expires_at_unix_ms, payload) VALUES('m1', 'chat', 1, 1, 0, '{}'), ('m2', 'channel', 1, 0, 0, '{}')");
        Exec(raw, "INSERT INTO saved_attachments(message_id, local_path) VALUES('m1', '/tmp/a'), ('m2', '/tmp/b')");

        await LocalStoreMigrator.MigrateAsync(raw, LocalStoreSchema.Steps, default).ConfigureAwait(true);

        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM messages"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM messages WHERE message_id = 'm1'"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM saved_attachments WHERE message_id = 'm2' AND room_id = 'channel'"));
    }

    [Fact]
    public async Task Migrator_V2Database_MigratesToCurrent_KeepsTheSavedPath()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.DbPath)!);
        await using ((await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(this._dir, "init.db")).ConfigureAwait(true)).ConfigureAwait(true))
        {
            // Opening a store initializes the SQLitePCL provider.
        }

        Guid messageId = Guid.CreateVersion7();
        using (SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWriteCreate;Pooling=False"))
        {
            await raw.OpenAsync().ConfigureAwait(true);
            await LocalStoreMigrator.MigrateAsync(raw, [LocalStoreSchema.V1, LocalStoreSchema.V2], default).ConfigureAwait(true);
            Assert.Equal(2L, Scalar(raw, "PRAGMA user_version"));
            Exec(raw, $"INSERT INTO saved_attachments(message_id, local_path) VALUES('{messageId:D}', '/tmp/v2-saved')");
        }

        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            Assert.Equal("/tmp/v2-saved", (await store.LoadSavedAttachmentPathsAsync().ConfigureAwait(true))[messageId]);
        }

        using SqliteConnection check = await this.OpenRawAsync().ConfigureAwait(true);
        Assert.Equal(LocalStoreSchema.CurrentVersion, Scalar(check, "PRAGMA user_version"));
    }

    [Fact]
    public async Task Migrator_V4Database_GainsTheMemberNames_AndKeepsItsMessages()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.DbPath)!);
        await using ((await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(this._dir, "init.db")).ConfigureAwait(true)).ConfigureAwait(true))
        {
            // Opening a store initializes the SQLitePCL provider.
        }

        using (SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWriteCreate;Pooling=False"))
        {
            await raw.OpenAsync().ConfigureAwait(true);
            await LocalStoreMigrator.MigrateAsync(raw, [LocalStoreSchema.V1, LocalStoreSchema.V2, LocalStoreSchema.V3, LocalStoreSchema.V4], default).ConfigureAwait(true);
            Exec(raw, "INSERT INTO messages(message_id, room_id, room_seq, mod_seq, expires_at_unix_ms, payload) VALUES('m1', 'r1', 1, 1, 0, '{}')");
        }

        Guid member = Guid.CreateVersion7();
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.SaveMemberNamesAsync([new MemberNameEntry(member, "Lan", false)]).ConfigureAwait(true);
            await store.SaveMemberNamesAsync([new MemberNameEntry(member, string.Empty, true)]).ConfigureAwait(true);
            Assert.Equal([new MemberNameEntry(member, string.Empty, true)], await store.LoadMemberNamesAsync().ConfigureAwait(true));
        }

        using SqliteConnection check = await this.OpenRawAsync().ConfigureAwait(true);
        Assert.Equal(5L, Scalar(check, "PRAGMA user_version"));
        Assert.Equal(1L, Scalar(check, "SELECT count(*) FROM messages"));
    }

    [Fact]
    public void Schema_StepsCountEqualsCurrentVersion() =>
        Assert.Equal(LocalStoreSchema.CurrentVersion, LocalStoreSchema.Steps.Count);

    [Fact]
    public async Task Migrator_EmptyDatabase_AppliesAllStepsInOrder()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.DbPath)!);
        _ = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(this._dir, "init.db")).ConfigureAwait(true); // initializes the SQLitePCL provider
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWriteCreate;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        await LocalStoreMigrator.MigrateAsync(raw, s_twoSteps, default).ConfigureAwait(true);

        Assert.Equal(2L, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='messages'"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='test_added'"));
    }

    [Fact]
    public async Task Migrator_AtCurrentVersion_IsNoOp()
    {
        await this.CreateDatabaseAsync(downgradeToV1: false).ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        long schemaBefore = Scalar(raw, "PRAGMA schema_version");
        await LocalStoreMigrator.MigrateAsync(raw, default).ConfigureAwait(true);
        Assert.Equal(LocalStoreSchema.CurrentVersion, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(schemaBefore, Scalar(raw, "PRAGMA schema_version"));
    }

    [Fact]
    public async Task Migrator_FailingStep_RollsBackSchemaAndVersion()
    {
        await this.CreateDatabaseAsync(downgradeToV1: true).ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        string[] steps = [LocalStoreSchema.Steps[0], "CREATE TABLE ok_before_fail(id INTEGER); THIS IS NOT SQL;"];
        _ = await Assert.ThrowsAsync<SqliteException>(() => LocalStoreMigrator.MigrateAsync(raw, steps, default)).ConfigureAwait(true);

        Assert.Equal(1L, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(0L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='ok_before_fail'"));
    }

    [Fact]
    public async Task Migrator_DatabaseNewerThanSteps_ThrowsTypedExceptionAndWritesNothing()
    {
        await this.CreateDatabaseAsync(downgradeToV1: false).ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        Exec(raw, "PRAGMA user_version = 99");
        long schemaBefore = Scalar(raw, "PRAGMA schema_version");

        LocalStoreSchemaTooNewException ex = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(
            () => LocalStoreMigrator.MigrateAsync(raw, default)).ConfigureAwait(true);
        Assert.Equal(99L, ex.DatabaseVersion);
        Assert.Equal(LocalStoreSchema.CurrentVersion, ex.SupportedVersion);
        Assert.Equal(schemaBefore, Scalar(raw, "PRAGMA schema_version"));
    }

    [Fact]
    public async Task OpenAsync_NewerSchema_ThrowsTypedException_NotSqliteOrIoException()
    {
        await this.CreateDatabaseAsync(downgradeToV1: false).ConfigureAwait(true);
        using (SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true))
        {
            Exec(raw, "PRAGMA user_version = 99");
        }

        SqliteConnection.ClearAllPools();
        LocalStoreSchemaTooNewException ex = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(
            () => SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath)).ConfigureAwait(true);
        Assert.Equal(99L, ex.DatabaseVersion);
        Assert.Equal(LocalStoreSchema.CurrentVersion, ex.SupportedVersion);
        Assert.Contains("newer app version", ex.Message, StringComparison.Ordinal);
        _ = Assert.IsType<InvalidOperationException>(ex, exactMatch: false);

        string blocker = Path.Combine(this._dir, "blocker");
        await File.WriteAllTextAsync(blocker, "x").ConfigureAwait(true);
        Exception other = await Record.ExceptionAsync(
            () => SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(blocker, "workspace.db"))).ConfigureAwait(true);
        Assert.NotNull(other);
        Assert.IsNotType<LocalStoreSchemaTooNewException>(other);
    }

    [Fact]
    public async Task OpenAsync_NewerSchema_LeavesFileUntouched()
    {
        await this.CreateDatabaseAsync(downgradeToV1: false).ConfigureAwait(true);
        using (SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true))
        {
            Exec(raw, "PRAGMA user_version = 99");
        }

        SqliteConnection.ClearAllPools();
        _ = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(
            () => SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath)).ConfigureAwait(true);
        SqliteConnection.ClearAllPools();

        using SqliteConnection check = await this.OpenRawAsync().ConfigureAwait(true);
        Assert.Equal(99L, Scalar(check, "PRAGMA user_version"));
        Assert.Equal(9L, Scalar(check, "SELECT count(*) FROM sqlite_master WHERE type='table'"));
        Assert.Equal(1L, Scalar(check, "SELECT count(*) FROM messages"));
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return (long)cmd.ExecuteScalar()!;
    }

    private static void Exec(SqliteConnection connection, string sql)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        _ = cmd.ExecuteNonQuery();
    }

    private async Task CreateDatabaseAsync(bool downgradeToV1)
    {
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        Guid room = Guid.NewGuid();
        await store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "r",
            LastActivityAtUtc = DateTimeOffset.UtcNow,
        }).ConfigureAwait(true);
        await store.UpsertMessagesAsync(room,
        [
            new StoredMessage(new ChatMessageItem { MessageId = Guid.NewGuid(), RoomId = room, RoomSeq = 1, SenderId = Guid.NewGuid(), SenderName = "An", Body = "hi", CreatedAtUtc = DateTimeOffset.UtcNow }, 1, 0),
        ]).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        SqliteConnection.ClearAllPools();
        if (downgradeToV1)
        {
            using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
            Exec(raw, "DROP INDEX ix_messages_expiry");
            Exec(raw, "ALTER TABLE saved_attachments DROP COLUMN room_id");
            Exec(raw, "PRAGMA user_version = 1");
        }

        SqliteConnection.ClearAllPools();
    }

    private async Task<SqliteConnection> OpenRawAsync()
    {
        SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWrite;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        return raw;
    }
}
