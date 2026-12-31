// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence.Migrations;

/// <summary>
/// <see cref="SqlMigrationRunner"/> against work that outlasts the command timeout of the connection string, and
/// against failures: which script is named, and what a lost connection or a cancel does.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlMigrationRunnerLimitsIntegrationTests : IAsyncLifetime
{
    private const string LastScript = "0050_channel_account_health.sql";
    private const string TakeRunnerLock = "SELECT pg_advisory_lock(78880001);";

    private static readonly TimeSpan s_held = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(120);

    private readonly PostgresTestDatabase _postgres = new(empty: true);

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _impatient = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _admin = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        NpgsqlConnectionStringBuilder oneSecond = new(_postgres.GetConnectionString()) { CommandTimeout = 1 };
        _impatient = PostgresDataSourceFactory.Create(oneSecond.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        await _impatient.DisposeAsync().ConfigureAwait(false);
        await _admin.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Migrate_WaitsForAnotherRunnerLongerThanTheCommandTimeout()
    {
        NpgsqlConnection other = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (other.ConfigureAwait(true))
        {
            await ExecAsync(other, TakeRunnerLock).ConfigureAwait(true);
            Task migration = SqlMigrationRunner.MigrateAsync(_impatient);

            await Task.Delay(s_held).ConfigureAwait(true);
            Assert.False(migration.IsCompleted);
            await ExecAsync(other, "SELECT pg_advisory_unlock(78880001);").ConfigureAwait(true);

            await migration.WaitAsync(s_limit).ConfigureAwait(true);
        }

        Assert.Equal(1L, await this.RecordedAsync(LastScript).ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_PendingScriptWaitsForATableLockLongerThanTheCommandTimeout()
    {
        await this.LeaveLastScriptPendingAsync().ConfigureAwait(true);
        NpgsqlConnection other = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (other.ConfigureAwait(true))
        {
            await ExecAsync(other, "BEGIN; LOCK TABLE omni_channel_account IN ACCESS EXCLUSIVE MODE;").ConfigureAwait(true);
            Task migration = SqlMigrationRunner.MigrateAsync(_impatient);

            await Task.Delay(s_held).ConfigureAwait(true);
            Assert.False(migration.IsCompleted);
            await ExecAsync(other, "COMMIT;").ConfigureAwait(true);

            await migration.WaitAsync(s_limit).ConfigureAwait(true);
        }

        Assert.Equal(1L, await this.RecordedAsync(LastScript).ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_SlowRecordAndSlowCommit_OutlastTheCommandTimeout()
    {
        // One trigger slows the row that records a script; a deferred one runs inside COMMIT, where the deferred work of a
        // script would.
        await this.ExecAsync(
            """
            CREATE TABLE schema_migrations (
                version         text PRIMARY KEY,
                checksum        bytea NOT NULL,
                applied_at      timestamptz NOT NULL DEFAULT now()
            );
            CREATE FUNCTION slow() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN PERFORM pg_sleep(3); RETURN NULL; END $$;
            CREATE TRIGGER slow_record AFTER INSERT ON schema_migrations
                FOR EACH ROW WHEN (NEW.version = '0001_baseline.sql') EXECUTE FUNCTION slow();
            CREATE CONSTRAINT TRIGGER slow_commit AFTER INSERT ON schema_migrations
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW.version = '0002_registry_external_account_uid.sql') EXECUTE FUNCTION slow();
            """).ConfigureAwait(true);

        await SqlMigrationRunner.MigrateAsync(_impatient).WaitAsync(s_limit).ConfigureAwait(true);

        Assert.Equal(1L, await this.RecordedAsync(LastScript).ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_ScriptThatFails_IsNamedAndItsErrorTextStaysOutOfTheMessage()
    {
        await this.LeaveLastScriptPendingAsync().ConfigureAwait(true);
        await this.OnAlterTableAsync("RAISE EXCEPTION 'SENTINEL-0901' USING ERRCODE = '23505';").ConfigureAwait(true);

        MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
            () => SqlMigrationRunner.MigrateAsync(_impatient)).ConfigureAwait(true);

        Assert.Equal(LastScript, failure.ScriptName);
        Assert.Contains(LastScript, failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", failure.Message, StringComparison.Ordinal);
        Assert.Equal("23505", Assert.IsType<PostgresException>(failure.InnerException).SqlState);
        Assert.Equal(0L, await this.RecordedAsync(LastScript).ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_ConnectionLostInAScript_ReportsTheScriptAndNotTheUnlock()
    {
        await this.LeaveLastScriptPendingAsync().ConfigureAwait(true);
        await this.OnAlterTableAsync("PERFORM pg_terminate_backend(pg_backend_pid()); PERFORM pg_sleep(30);").ConfigureAwait(true);

        MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
            () => SqlMigrationRunner.MigrateAsync(_impatient).WaitAsync(s_limit)).ConfigureAwait(true);

        Assert.Equal(LastScript, failure.ScriptName);
        Assert.Equal(PostgresErrorCodes.AdminShutdown, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
    }

    [Fact]
    public async Task Migrate_CancelledWhileWaiting_Ends()
    {
        NpgsqlConnection other = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (other.ConfigureAwait(true))
        {
            await ExecAsync(other, TakeRunnerLock).ConfigureAwait(true);
            using CancellationTokenSource cancel = new();
            Task migration = SqlMigrationRunner.MigrateAsync(_impatient, cancel.Token);
            await Task.Delay(s_held).ConfigureAwait(true);
            Assert.False(migration.IsCompleted);

            await cancel.CancelAsync().ConfigureAwait(true);

            MigrationCancelledException cancelled = await Assert.ThrowsAsync<MigrationCancelledException>(
                () => migration.WaitAsync(s_limit)).ConfigureAwait(true);
            Assert.Null(cancelled.ScriptName);
        }
    }

    [Fact]
    public async Task Migrate_CancelledInAScript_NamesIt()
    {
        await this.LeaveLastScriptPendingAsync().ConfigureAwait(true);
        NpgsqlConnection other = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (other.ConfigureAwait(true))
        {
            await ExecAsync(other, "BEGIN; LOCK TABLE omni_channel_account IN ACCESS EXCLUSIVE MODE;").ConfigureAwait(true);
            using CancellationTokenSource cancel = new();
            Task migration = SqlMigrationRunner.MigrateAsync(_impatient, cancel.Token);
            await Task.Delay(s_held).ConfigureAwait(true);
            Assert.False(migration.IsCompleted);

            await cancel.CancelAsync().ConfigureAwait(true);

            MigrationCancelledException cancelled = await Assert.ThrowsAsync<MigrationCancelledException>(
                () => migration.WaitAsync(s_limit)).ConfigureAwait(true);
            Assert.Equal(LastScript, cancelled.ScriptName);
        }
    }

    [Fact]
    public async Task Migrate_ChangedScript_IsNamed()
    {
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE schema_migrations SET checksum = '\\x00' WHERE version = '{LastScript}';").ConfigureAwait(true);

        MigrationFailedException failure = await Assert.ThrowsAsync<MigrationFailedException>(
            () => SqlMigrationRunner.MigrateAsync(_impatient)).ConfigureAwait(true);

        Assert.Equal(LastScript, failure.ScriptName);
        _ = Assert.IsType<InvalidOperationException>(failure.InnerException);
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql)
    {
        using NpgsqlCommand cmd = new(sql, connection);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand cmd = _admin.CreateCommand(sql);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<long> RecordedAsync(string version)
    {
        using NpgsqlCommand cmd = _admin.CreateCommand("SELECT count(*) FROM schema_migrations WHERE version = $1");
        _ = cmd.Parameters.AddWithValue(version);
        return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    // Scripts are idempotent, so forgetting the last one makes the runner apply its ALTER TABLE again.
    private async Task LeaveLastScriptPendingAsync()
    {
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
        await this.ExecAsync($"DELETE FROM schema_migrations WHERE version = '{LastScript}';").ConfigureAwait(false);
    }

    private Task OnAlterTableAsync(string body) => this.ExecAsync(
        $$"""
        CREATE FUNCTION on_alter() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN {{body}} END $$;
        CREATE EVENT TRIGGER on_alter ON ddl_command_start WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION on_alter();
        """);
}
