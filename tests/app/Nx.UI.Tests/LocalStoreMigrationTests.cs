// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests;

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
        await this.CreateV1DatabaseAsync().ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        await LocalStoreMigrator.MigrateAsync(raw, s_twoSteps, default).ConfigureAwait(true);

        Assert.Equal(2L, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(7L, Scalar(raw, "SELECT test_flag FROM messages"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='test_added'"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM rooms"));
        Assert.Equal(1L, Scalar(raw, "SELECT count(*) FROM messages"));
        Assert.Equal(1, LocalStoreSchema.CurrentVersion);
    }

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
        await this.CreateV1DatabaseAsync().ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        long schemaBefore = Scalar(raw, "PRAGMA schema_version");
        await LocalStoreMigrator.MigrateAsync(raw, default).ConfigureAwait(true);
        Assert.Equal(1L, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(schemaBefore, Scalar(raw, "PRAGMA schema_version"));
    }

    [Fact]
    public async Task Migrator_FailingStep_RollsBackSchemaAndVersion()
    {
        await this.CreateV1DatabaseAsync().ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        string[] steps = [LocalStoreSchema.Steps[0], "CREATE TABLE ok_before_fail(id INTEGER); THIS IS NOT SQL;"];
        _ = await Assert.ThrowsAsync<SqliteException>(() => LocalStoreMigrator.MigrateAsync(raw, steps, default)).ConfigureAwait(true);

        Assert.Equal(1L, Scalar(raw, "PRAGMA user_version"));
        Assert.Equal(0L, Scalar(raw, "SELECT count(*) FROM sqlite_master WHERE name='ok_before_fail'"));
    }

    [Fact]
    public async Task Migrator_DatabaseNewerThanSteps_ThrowsTypedExceptionAndWritesNothing()
    {
        await this.CreateV1DatabaseAsync().ConfigureAwait(true);
        using SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true);
        Exec(raw, "PRAGMA user_version = 99");
        long schemaBefore = Scalar(raw, "PRAGMA schema_version");

        LocalStoreSchemaTooNewException ex = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(
            () => LocalStoreMigrator.MigrateAsync(raw, default)).ConfigureAwait(true);
        Assert.Equal(99L, ex.DatabaseVersion);
        Assert.Equal(1, ex.SupportedVersion);
        Assert.Equal(schemaBefore, Scalar(raw, "PRAGMA schema_version"));
    }

    [Fact]
    public async Task OpenAsync_NewerSchema_ThrowsTypedException_NotSqliteOrIoException()
    {
        await this.CreateV1DatabaseAsync().ConfigureAwait(true);
        using (SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true))
        {
            Exec(raw, "PRAGMA user_version = 99");
        }

        SqliteConnection.ClearAllPools();
        LocalStoreSchemaTooNewException ex = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(
            () => SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath)).ConfigureAwait(true);
        Assert.Equal(99L, ex.DatabaseVersion);
        Assert.Equal(1, ex.SupportedVersion);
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
        await this.CreateV1DatabaseAsync().ConfigureAwait(true);
        using (SqliteConnection raw = await this.OpenRawAsync().ConfigureAwait(true))
        {
            Exec(raw, "PRAGMA user_version = 99");
        }

        SqliteConnection.ClearAllPools();
        byte[] before = await File.ReadAllBytesAsync(this.DbPath).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<LocalStoreSchemaTooNewException>(
            () => SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath)).ConfigureAwait(true);
        SqliteConnection.ClearAllPools();

        using SqliteConnection check = await this.OpenRawAsync().ConfigureAwait(true);
        Assert.Equal(99L, Scalar(check, "PRAGMA user_version"));
        Assert.Equal(8L, Scalar(check, "SELECT count(*) FROM sqlite_master WHERE type='table'"));
        Assert.Equal(1L, Scalar(check, "SELECT count(*) FROM messages"));
        byte[] after = await File.ReadAllBytesAsync(this.DbPath).ConfigureAwait(true);
        Assert.True(before.AsSpan().SequenceEqual(after));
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

    private async Task CreateV1DatabaseAsync()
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
    }

    private async Task<SqliteConnection> OpenRawAsync()
    {
        SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWrite;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        return raw;
    }
}
