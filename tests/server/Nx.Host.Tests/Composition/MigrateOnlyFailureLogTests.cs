// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests.Composition;

/// <summary>What the migration job, and the Host that migrates by itself, write when a migration fails or is stopped.</summary>
public sealed class MigrateOnlyFailureLogTests
{
    private const string LastScript = "0050_channel_account_health.sql";

    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task NoServer_LogsBothExceptionTypes()
    {
        CapturingLogger logger = new();
        HostOptions options = new()
        {
            MigrateOnly = true,
            PostgresConnectionString = "Host=127.0.0.1;Port=1;Database=nx;Username=nx;Password=x;Timeout=10",
        };

        int exitCode = await Program.RunMigrateOnlyAsync(options, logger, default);

        Assert.Equal(1, exitCode);
        string line = Assert.Single(logger.Entries);
        Assert.Contains("Script=none, ExceptionType=NpgsqlException, InnerExceptionType=", line, StringComparison.Ordinal);
        Assert.DoesNotContain("InnerExceptionType=none", line, StringComparison.Ordinal);
        Assert.Contains("SqlState=none", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelled_ExitsNonZeroAndSaysSo()
    {
        CapturingLogger logger = new();
        HostOptions options = new()
        {
            MigrateOnly = true,
            PostgresConnectionString = "Host=127.0.0.1;Port=1;Database=nx;Username=nx;Password=x",
        };
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        int exitCode = await Program.RunMigrateOnlyAsync(options, logger, cancelled.Token);

        Assert.Equal(1, exitCode);
        Assert.Contains("Migration cancelled before it finished (Script=none);", Assert.Single(logger.Entries), StringComparison.Ordinal);
    }

    [Fact]
    public void GaveUpOnALock_SaysWhatItWaitedForAndThatRunningAgainIsSafe()
    {
        CapturingLogger logger = new();
        PostgresException refusal = new("SENTINEL-0901", "ERROR", "ERROR", PostgresErrorCodes.LockNotAvailable);

        Program.LogMigrationFailure(
            logger,
            new MigrationFailedException(LastScript, "omni_quick_reply", TimeSpan.FromMinutes(10), refusal));

        string line = Assert.Single(logger.Entries);
        Assert.Contains("Migration gave up waiting for a lock", line, StringComparison.Ordinal);
        Assert.Contains($"(Script={LastScript}, WaitedFor=omni_quick_reply, SqlState=55P03)", line, StringComparison.Ordinal);
        Assert.Contains("running the migration again is safe", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", logger.Dump() + string.Join('\n', logger.States), StringComparison.Ordinal);
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task FailedScript_LogsItsNameAndSqlStateWithoutTheErrorText()
    {
        PostgresTestDatabase postgres = new(empty: true);
        await postgres.StartAsync();
        try
        {
            NpgsqlDataSource admin = PostgresDataSourceFactory.Create(postgres.GetConnectionString());
            await using (admin)
            {
                await LeaveLastScriptPendingAsync(admin);
                await ExecAsync(
                    admin,
                    """
                    CREATE FUNCTION on_alter() RETURNS event_trigger LANGUAGE plpgsql
                        AS $$ BEGIN RAISE EXCEPTION 'SENTINEL-0901' USING ERRCODE = '23505'; END $$;
                    CREATE EVENT TRIGGER on_alter ON ddl_command_start WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION on_alter();
                    """);
            }

            CapturingLogger logger = new();
            HostOptions options = new() { MigrateOnly = true, PostgresConnectionString = postgres.GetConnectionString() };

            int exitCode = await Program.RunMigrateOnlyAsync(options, logger, default);

            Assert.Equal(1, exitCode);
            string line = Assert.Single(logger.Entries);
            Assert.Contains(
                $"Script={LastScript}, ExceptionType=PostgresException, InnerExceptionType=none, SqlState=23505",
                line,
                StringComparison.Ordinal);
            string everything = logger.Dump() + string.Join('\n', logger.States);
            Assert.DoesNotContain("SENTINEL", everything, StringComparison.Ordinal);
            Assert.DoesNotContain("ALTER TABLE", everything, StringComparison.Ordinal);
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task CancelledWaitingForTheLock_SaysSo()
    {
        PostgresTestDatabase postgres = new(empty: true);
        await postgres.StartAsync();
        try
        {
            NpgsqlDataSource admin = PostgresDataSourceFactory.Create(postgres.GetConnectionString());
            await using (admin)
            {
                NpgsqlConnection other = await admin.OpenConnectionAsync();
                await using (other)
                {
                    using NpgsqlCommand hold = new("SELECT pg_advisory_lock(78880001);", other);
                    _ = await hold.ExecuteNonQueryAsync();

                    CapturingLogger logger = new();
                    HostOptions options = new() { MigrateOnly = true, PostgresConnectionString = postgres.GetConnectionString() };
                    using CancellationTokenSource cancel = new();
                    Task<int> run = Program.RunMigrateOnlyAsync(options, logger, cancel.Token);
                    await WaitForSessionsAsync(admin, "wait_event_type = 'Lock'", 1);

                    await cancel.CancelAsync();

                    Assert.Equal(1, await run.WaitAsync(s_limit));
                    Assert.Contains(
                        "(Script=none, waiting for the migration lock)",
                        Assert.Single(logger.Entries),
                        StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task HostThatMigratesByItself_LogsTheFailedScriptAndEnds()
    {
        PostgresTestDatabase postgres = new(empty: true);
        await postgres.StartAsync();
        int exitCodeBefore = Environment.ExitCode;
        try
        {
            NpgsqlDataSource admin = PostgresDataSourceFactory.Create(postgres.GetConnectionString());
            await using (admin)
            {
                await SqlMigrationRunner.MigrateAsync(admin);
                await ExecAsync(admin, $"UPDATE schema_migrations SET checksum = '\\x00' WHERE version = '{LastScript}';");
            }

            CapturingLogger logger = new();
            // Development, because the test connects as a superuser.
            HostOptions options = new()
            {
                AutoMigrate = true,
                EnvironmentName = "Development",
                PostgresConnectionString = postgres.GetConnectionString(),
            };
            using CancellationTokenSource stop = new();

            await PostgresHost.RunAsync(options, NullLoggerFactory.Instance, logger, stop).WaitAsync(s_limit);

            Assert.Equal(1, Environment.ExitCode);
            _ = Assert.Single(logger.Entries, line => line.Contains($"Script={LastScript}", StringComparison.Ordinal));
        }
        finally
        {
            Environment.ExitCode = exitCodeBefore;
            await postgres.DisposeAsync();
        }
    }

    /// <summary>
    /// The real process, because the handler of SIGTERM is wired in <c>Main</c>: a stop has to end the statement on the
    /// server, not only the client, or its locks stay until the script is done.
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task Sigterm_CancelsTheRunningStatementAndExits()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        PostgresTestDatabase postgres = new(empty: true);
        await postgres.StartAsync();
        try
        {
            NpgsqlDataSource admin = PostgresDataSourceFactory.Create(postgres.GetConnectionString());
            await using (admin)
            {
                await LeaveLastScriptPendingAsync(admin);
                await ExecAsync(
                    admin,
                    """
                    CREATE FUNCTION on_alter() RETURNS event_trigger LANGUAGE plpgsql
                        AS $$ BEGIN PERFORM pg_sleep(600); END $$;
                    CREATE EVENT TRIGGER on_alter ON ddl_command_start WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION on_alter();
                    """);

                using Process host = StartMigrateOnly(postgres.GetConnectionString());
                try
                {
                    await WaitForSessionsAsync(admin, "wait_event = 'PgSleep'", 1);
                    using Process kill = Process.Start("kill", ["-TERM", host.Id.ToString(CultureInfo.InvariantCulture)]);
                    await kill.WaitForExitAsync().WaitAsync(s_limit);
                    string output = await host.StandardOutput.ReadToEndAsync().WaitAsync(s_limit);
                    await host.WaitForExitAsync().WaitAsync(s_limit);

                    Assert.Equal(1, host.ExitCode);
                    Assert.Contains($"(Script={LastScript})", output, StringComparison.Ordinal);
                    await WaitForSessionsAsync(admin, "wait_event = 'PgSleep'", 0);
                }
                finally
                {
                    if (!host.HasExited)
                    {
                        host.Kill();
                    }
                }
            }
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }

    private static Process StartMigrateOnly(string connectionString)
    {
        ProcessStartInfo start = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
        };
        // The dependencies of the test project, which holds every assembly the host needs next to Nx.Host.dll.
        start.ArgumentList.Add("exec");
        foreach ((string option, string file) in new[] { ("--depsfile", "deps"), ("--runtimeconfig", "runtimeconfig") })
        {
            start.ArgumentList.Add(option);
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, $"Nx.Host.Tests.{file}.json"));
        }

        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Nx.Host.dll"));
        start.Environment["NX_MIGRATE_ONLY"] = "true";
        start.Environment["NX_POSTGRES_CONNECTION_STRING"] = connectionString;
        return Process.Start(start)!;
    }

    private static async Task LeaveLastScriptPendingAsync(NpgsqlDataSource admin)
    {
        await SqlMigrationRunner.MigrateAsync(admin).ConfigureAwait(false);
        await ExecAsync(admin, $"DELETE FROM schema_migrations WHERE version = '{LastScript}';").ConfigureAwait(false);
    }

    private static async Task ExecAsync(NpgsqlDataSource dataSource, string sql)
    {
        using NpgsqlCommand cmd = dataSource.CreateCommand(sql);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task WaitForSessionsAsync(NpgsqlDataSource admin, string condition, long expected)
    {
        using CancellationTokenSource limit = new(s_limit);
        using PeriodicTimer poll = new(TimeSpan.FromMilliseconds(100));
        do
        {
            using NpgsqlCommand cmd = admin.CreateCommand(
                $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {condition}");
            if ((long)(await cmd.ExecuteScalarAsync(limit.Token).ConfigureAwait(false))! == expected)
            {
                return;
            }
        }
        while (await poll.WaitForNextTickAsync(limit.Token).ConfigureAwait(false));
    }
}
