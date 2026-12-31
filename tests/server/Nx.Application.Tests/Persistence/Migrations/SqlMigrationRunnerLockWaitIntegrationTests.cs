// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence.Migrations;

/// <summary>
/// <see cref="SqlMigrationRunner"/> behind a lock that somebody else holds: it stands aside, tries again, and in the
/// end gives up, so that nobody else waits behind a migration.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlMigrationRunnerLockWaitIntegrationTests : IAsyncLifetime
{
    private const string Script = "9999_lock_wait.sql";
    private const string PublicScript = "0050_channel_account_health.sql";

    // Every attempt counts itself in a sequence, which a rollback does not undo.
    private const string TwoTables =
        "SELECT nextval('tries'); ALTER TABLE first_table ADD COLUMN added int; ALTER TABLE second_table ADD COLUMN added int;";

    private const string ReadSecond = "BEGIN; SELECT count(*) FROM second_table;";

    private const string RunnerSession =
        """
        SELECT a.pid FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid
        WHERE l.locktype = 'advisory' AND l.granted AND a.datname = current_database()
        """;

    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(60);

    private readonly PostgresTestDatabase _postgres = new(empty: true);

    private NpgsqlDataSource _admin = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _admin = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await this.ExecAsync("CREATE SEQUENCE tries; CREATE TABLE first_table (id int); CREATE TABLE second_table (id int);")
            .ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        await _admin.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ReaderThatLetsGo_DuringTheWaitOthersReadWhatTheScriptHadLocked_AndTheScriptApplies()
    {
        NpgsqlConnection reader = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (reader.ConfigureAwait(true))
        {
            await ExecAsync(reader, ReadSecond).ConfigureAwait(true);
            Task migration = this.ApplyAsync(TwoTables, Waits(1000, 2000, 300_000), default);
            // Refused at second_table means that the script holds first_table.
            await this.WaitForAsync(
                "SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'second_table'::regclass AND NOT granted)")
                .ConfigureAwait(true);

            _ = await this.ScalarAsync("SELECT count(*) FROM first_table").WaitAsync(s_limit).ConfigureAwait(true);
            Assert.False(migration.IsCompleted);
            await ExecAsync(reader, "COMMIT;").ConfigureAwait(true);

            await migration.WaitAsync(s_limit).ConfigureAwait(true);
        }

        Assert.Equal(2L, await this.AddedColumnsAsync().ConfigureAwait(true));
        Assert.Equal(1L, await this.RecordedAsync(Script).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReaderThatStays_GivesUpNamingTheTable_AndNothingOfTheScriptStays()
    {
        NpgsqlConnection reader = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (reader.ConfigureAwait(true))
        {
            await ExecAsync(reader, ReadSecond).ConfigureAwait(true);

            MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
                () => this.ApplyAsync(TwoTables, Waits(1000, 200, 6000), default).WaitAsync(s_limit)).ConfigureAwait(true);

            Assert.Equal(Script, failure.ScriptName);
            Assert.Equal("second_table", failure.LockWaitedFor);
            Assert.Contains("(waited for: second_table)", failure.Message, StringComparison.Ordinal);
            Assert.Contains("running the migration again is safe", failure.Message, StringComparison.Ordinal);
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
            Assert.True((long)(await this.ScalarAsync("SELECT last_value FROM tries").ConfigureAwait(true))! > 1);
        }

        Assert.Equal(0L, await this.AddedColumnsAsync().ConfigureAwait(true));
        Assert.Equal(0L, await this.RecordedAsync(Script).ConfigureAwait(true));
    }

    [Fact]
    public async Task PauseThatWouldPassTheLimit_GivesUpAtOnce()
    {
        NpgsqlConnection reader = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (reader.ConfigureAwait(true))
        {
            await ExecAsync(reader, ReadSecond).ConfigureAwait(true);

            MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
                () => this.ApplyAsync(TwoTables, Waits(200, 600_000, 60_000), default).WaitAsync(s_limit)).ConfigureAwait(true);

            Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
        }

        Assert.Equal(1L, await this.ScalarAsync("SELECT last_value FROM tries").ConfigureAwait(true));
    }

    [Fact]
    public async Task TimeLimit_CountsForTheWholeRun_FromTheFirstRefusal()
    {
        const string NextScript = "9999_lock_wait_next.sql";

        // The first script is refused once and then takes as long as the whole limit.
        const string Slow = "ALTER TABLE first_table ADD COLUMN added int; SELECT pg_sleep(8);";
        const string Blocked = "SELECT nextval('tries'); ALTER TABLE second_table ADD COLUMN added int;";

        NpgsqlConnection first = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        NpgsqlConnection second = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (first.ConfigureAwait(true))
        await using (second.ConfigureAwait(true))
        {
            await ExecAsync(first, "BEGIN; SELECT count(*) FROM first_table;").ConfigureAwait(true);
            await ExecAsync(second, ReadSecond).ConfigureAwait(true);
            Task migration = SqlMigrationRunner.ApplyPendingAsync(
                _admin,
                [Migration(Script, Slow), Migration(NextScript, Blocked)],
                Waits(500, 2000, 8000),
                default);
            await this.WaitForAsync(
                "SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'first_table'::regclass AND NOT granted)")
                .ConfigureAwait(true);
            await this.WaitForAsync($"SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pid IN ({RunnerSession}) AND state = 'idle')")
                .ConfigureAwait(true);
            await ExecAsync(first, "COMMIT;").ConfigureAwait(true);

            MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
                () => migration.WaitAsync(s_limit)).ConfigureAwait(true);

            Assert.Equal(NextScript, failure.ScriptName);
            Assert.Equal("second_table", failure.LockWaitedFor);
        }

        // No second try: the run had no time left.
        Assert.Equal(1L, await this.ScalarAsync("SELECT last_value FROM tries").ConfigureAwait(true));
        Assert.Equal(1L, await this.RecordedAsync(Script).ConfigureAwait(true));
    }

    [Fact]
    public async Task LookThatFails_DoesNotEndTheMigration()
    {
        // The runner holds the only connection of this pool, so the look for what it waits for cannot open one.
        NpgsqlConnectionStringBuilder oneConnection = new(_postgres.GetConnectionString()) { MaxPoolSize = 1, Timeout = 1 };
        NpgsqlDataSource narrow = PostgresDataSourceFactory.Create(oneConnection.ConnectionString);
        await using (narrow.ConfigureAwait(true))
        {
            NpgsqlConnection reader = await _admin.OpenConnectionAsync().ConfigureAwait(true);
            await using (reader.ConfigureAwait(true))
            {
                await ExecAsync(reader, ReadSecond).ConfigureAwait(true);

                MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
                    () => SqlMigrationRunner.ApplyPendingAsync(narrow, [Migration(Script, TwoTables)], Waits(4000, 100, 5000), default)
                        .WaitAsync(s_limit)).ConfigureAwait(true);

                Assert.Equal("unknown", failure.LockWaitedFor);
                Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
            }
        }
    }

    [Fact]
    public async Task DuringAPause_OnlyTheRunnerLockIsHeld_AndCancellingEndsAtOnce()
    {
        NpgsqlConnection reader = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (reader.ConfigureAwait(true))
        {
            await ExecAsync(reader, ReadSecond).ConfigureAwait(true);
            using CancellationTokenSource cancel = new();
            Task first = this.ApplyAsync(TwoTables, Waits(200, 600_000, 1_800_000), cancel.Token);
            await this.WaitForAsync(
                $"SELECT is_called AND EXISTS (SELECT 1 FROM pg_stat_activity WHERE pid IN ({RunnerSession}) AND state = 'idle') FROM tries")
                .ConfigureAwait(true);

            Assert.Equal(
                0L,
                await this.ScalarAsync($"SELECT count(*) FROM pg_locks WHERE locktype = 'relation' AND pid IN ({RunnerSession})")
                    .ConfigureAwait(true));
            Task second = this.ApplyAsync(TwoTables, Waits(1000, 200, 300_000), default);
            await this.WaitForAsync(
                "SELECT count(*) = 1 FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid " +
                "WHERE l.locktype = 'advisory' AND NOT l.granted AND a.datname = current_database()").ConfigureAwait(true);
            Assert.Equal(1L, await this.ScalarAsync("SELECT last_value FROM tries").ConfigureAwait(true));

            await cancel.CancelAsync().ConfigureAwait(true);

            MigrationCancelledException cancelled = await Assert.ThrowsAsync<MigrationCancelledException>(
                () => first.WaitAsync(s_limit)).ConfigureAwait(true);
            Assert.Equal(Script, cancelled.ScriptName);
            await ExecAsync(reader, "COMMIT;").ConfigureAwait(true);
            await second.WaitAsync(s_limit).ConfigureAwait(true);
        }

        Assert.Equal(1L, await this.RecordedAsync(Script).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeadlockVictim_IsTriedAgain()
    {
        const string LocksBoth =
            "SELECT nextval('tries'); LOCK TABLE first_table; SELECT pg_sleep(3); ALTER TABLE second_table ADD COLUMN added int;";

        NpgsqlConnection writer = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (writer.ConfigureAwait(true))
        {
            // Only the migration looks for the deadlock, so it is always the victim.
            await ExecAsync(writer, "SET deadlock_timeout = '60s'; BEGIN; INSERT INTO second_table VALUES (1);").ConfigureAwait(true);
            Task migration = this.ApplyAsync(LocksBoth, Waits(60_000, 100, 300_000), default);
            await this.WaitForAsync(
                "SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'first_table'::regclass AND mode = 'AccessExclusiveLock' AND granted)")
                .ConfigureAwait(true);

            await ExecAsync(writer, "SELECT count(*) FROM first_table; COMMIT;").WaitAsync(s_limit).ConfigureAwait(true);

            await migration.WaitAsync(s_limit).ConfigureAwait(true);
        }

        Assert.Equal(2L, await this.ScalarAsync("SELECT last_value FROM tries").ConfigureAwait(true));
        Assert.Equal(1L, await this.RecordedAsync(Script).ConfigureAwait(true));
    }

    [Fact]
    public async Task ScriptError_IsNotTriedAgain()
    {
        MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
            () => this.ApplyAsync("SELECT nextval('tries'); SELECT 1 / 0;", Waits(1000, 100, 30_000), default).WaitAsync(s_limit))
            .ConfigureAwait(true);

        Assert.Null(failure.LockWaitedFor);
        Assert.Equal(PostgresErrorCodes.DivisionByZero, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
        Assert.Equal(1L, await this.ScalarAsync("SELECT last_value FROM tries").ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_BehindAReader_DoesNotKeepLaterReadersWaiting()
    {
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(true);
        await this.ExecAsync($"DELETE FROM schema_migrations WHERE version = '{PublicScript}';").ConfigureAwait(true);
        NpgsqlConnection reader = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (reader.ConfigureAwait(true))
        {
            await ExecAsync(reader, "BEGIN; SELECT count(*) FROM omni_channel_account;").ConfigureAwait(true);
            Task migration = SqlMigrationRunner.MigrateAsync(_admin);
            await this.WaitForAsync(
                "SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'omni_channel_account'::regclass AND NOT granted)")
                .ConfigureAwait(true);

            _ = await this.ScalarAsync("SELECT count(*) FROM omni_channel_account").WaitAsync(s_limit).ConfigureAwait(true);
            Assert.False(migration.IsCompleted);
            await ExecAsync(reader, "COMMIT;").ConfigureAwait(true);

            await migration.WaitAsync(s_limit).ConfigureAwait(true);
        }

        Assert.Equal(1L, await this.RecordedAsync(PublicScript).ConfigureAwait(true));
    }

    private static SqlMigrationRunner.MigrationLockWaits Waits(int lockTimeout, int pause, int giveUpAfter) => new(
        TimeSpan.FromMilliseconds(lockTimeout),
        TimeSpan.FromMilliseconds(pause),
        TimeSpan.FromMilliseconds(giveUpAfter));

    private static async Task ExecAsync(NpgsqlConnection connection, string sql)
    {
        using NpgsqlCommand cmd = new(sql, connection);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static SqlMigrationRunner.MigrationScript Migration(string version, string sql)
        => new(version, sql, Encoding.UTF8.GetBytes(sql));

    private Task ApplyAsync(string sql, SqlMigrationRunner.MigrationLockWaits waits, CancellationToken ct)
        => SqlMigrationRunner.ApplyPendingAsync(_admin, [Migration(Script, sql)], waits, ct);

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand cmd = _admin.CreateCommand(sql);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        using NpgsqlCommand cmd = _admin.CreateCommand(sql);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private async Task<long> AddedColumnsAsync()
        => (long)(await this.ScalarAsync("SELECT count(*) FROM information_schema.columns WHERE column_name = 'added'")
            .ConfigureAwait(false))!;

    private async Task<long> RecordedAsync(string version)
        => (long)(await this.ScalarAsync($"SELECT count(*) FROM schema_migrations WHERE version = '{version}'")
            .ConfigureAwait(false))!;

    private async Task WaitForAsync(string condition)
    {
        using CancellationTokenSource limit = new(s_limit);
        using PeriodicTimer poll = new(TimeSpan.FromMilliseconds(50));
        do
        {
            if (await this.ScalarAsync(condition).ConfigureAwait(false) is true)
            {
                return;
            }
        }
        while (await poll.WaitForNextTickAsync(limit.Token).ConfigureAwait(false));
    }
}
