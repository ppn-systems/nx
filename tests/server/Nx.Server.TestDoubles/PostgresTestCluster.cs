// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace Nx.Server.TestDoubles;

/// <summary>
/// Process-wide PostgreSQL server for integration tests: one container per test process, migrations applied once into a
/// template database, and one cloned database per test case (<c>CREATE DATABASE ... TEMPLATE ...</c>).
/// Started lazily by the first caller (never by a static constructor); fails loudly when no server can be reached.
/// </summary>
internal static partial class PostgresTestCluster
{
    /// <summary>Optional superuser connection string of an existing server used instead of starting a container.</summary>
    internal const string ExternalConnectionVariable = "NX_TEST_POSTGRES_ADMIN_CONNECTION";

    /// <summary>Optional file the diagnostics line is appended to; the console drops what is written at process exit.</summary>
    private const string ReportFileVariable = "NX_TEST_REPORT_FILE";

    private const string Image = "postgres:17-alpine";
    private const string MaintenanceDatabase = "nx_it";

    private static readonly string s_runToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
    private static readonly string s_templateName = "nx_template_" + s_runToken;
    private static readonly SemaphoreSlim s_startGate = new(1, 1);
    private static readonly SemaphoreSlim s_cloneGate = new(1, 1);
    private static readonly ConcurrentDictionary<string, byte> s_created = new(StringComparer.Ordinal);

    private static PostgreSqlContainer? s_container;
    private static NpgsqlConnectionStringBuilder? s_maintenance;
    private static bool s_external;
    private static bool s_started;
    private static string s_cloneStrategy = string.Empty;
    private static long s_counter;
    private static long s_templateMs;
    private static long s_defaultCloneMs;
    private static long s_fileCopyCloneMs;
    private static long s_cloneCount;
    private static long s_cloneTotalMs;
    private static long s_cloneMaxMs;
    private static long s_gateWaitMs;
    private static long s_maxSessions;
    private static int s_containersStarted;

    [GeneratedRegex("^t_[a-z0-9]+_[0-9a-f]{6}_[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnedDatabaseName();

    /// <summary>Creates a database cloned from the migrated template and returns its superuser connection string.</summary>
    internal static async Task<(string Name, string ConnectionString)> CreateDatabaseAsync(string label, bool empty)
    {
        await EnsureStartedAsync().ConfigureAwait(false);
        string name = string.Create(CultureInfo.InvariantCulture, $"t_{Sanitize(label)}_{s_runToken}_{Interlocked.Increment(ref s_counter)}");

        long waitStart = Stopwatch.GetTimestamp();
        await s_cloneGate.WaitAsync().ConfigureAwait(false);
        _ = Interlocked.Add(ref s_gateWaitMs, (long)Stopwatch.GetElapsedTime(waitStart).TotalMilliseconds);
        try
        {
            long cloneStart = Stopwatch.GetTimestamp();
            string sql = empty
                ? $"CREATE DATABASE \"{name}\""
                : $"CREATE DATABASE \"{name}\" TEMPLATE \"{s_templateName}\"{s_cloneStrategy}";
            await ExecuteMaintenanceAsync(sql).ConfigureAwait(false);
            if (!empty)
            {
                long ms = (long)Stopwatch.GetElapsedTime(cloneStart).TotalMilliseconds;
                s_cloneCount++;
                s_cloneTotalMs += ms;
                s_cloneMaxMs = Math.Max(s_cloneMaxMs, ms);
            }
        }
        finally
        {
            _ = s_cloneGate.Release();
        }

        _ = s_created.TryAdd(name, 0);
        return (name, ConnectionStringFor(name));
    }

    /// <summary>Drops a database created by <see cref="CreateDatabaseAsync"/>; only a missing database is tolerated.</summary>
    internal static async Task DropDatabaseAsync(string name)
    {
        try
        {
            await ExecuteMaintenanceAsync($"DROP DATABASE \"{name}\" WITH (FORCE)").ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            // already gone
        }

        _ = s_created.TryRemove(name, out _);
    }

    private static string ConnectionStringFor(string database)
    {
        NpgsqlConnectionStringBuilder csb = new(s_maintenance!.ConnectionString) { Database = database, Pooling = true };
        return csb.ConnectionString;
    }

    private static string Sanitize(string label)
    {
        char[] chars = label.ToLowerInvariant().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(chars[i]))
            {
                chars[i] = 'x';
            }
        }

        string s = new(chars);
        return s.Length > 24 ? s[..24] : (s.Length == 0 ? "db" : s);
    }

    private static async Task EnsureStartedAsync()
    {
        if (Volatile.Read(ref s_started))
        {
            return;
        }

        await s_startGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (s_started)
            {
                return;
            }

            await StartCoreAsync().ConfigureAwait(false);
            Volatile.Write(ref s_started, true);
        }
        finally
        {
            _ = s_startGate.Release();
        }
    }

    private static async Task StartCoreAsync()
    {
        string? externalConnection = Environment.GetEnvironmentVariable(ExternalConnectionVariable);
        if (!string.IsNullOrWhiteSpace(externalConnection))
        {
            s_external = true;
            s_maintenance = new NpgsqlConnectionStringBuilder(externalConnection) { Pooling = false };
            AppDomain.CurrentDomain.ProcessExit += static (_, _) => CleanupExternal();
            await SweepLeftoversAsync().ConfigureAwait(false);
        }
        else
        {
            PostgreSqlContainer? started = null;
            try
            {
                started = new PostgreSqlBuilder()
                    .WithImage(Image)
                    .WithDatabase(MaintenanceDatabase)
                    .WithCommand("-c", "max_connections=300", "-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off")
                    .Build();
                await started.StartAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (started is not null)
                {
                    await started.DisposeAsync().ConfigureAwait(false);
                }

                throw new InvalidOperationException(
                    "PostgreSQL test server could not be started (is Docker running?) and " + ExternalConnectionVariable + " is not set: " + ex.Message,
                    ex);
            }

            s_container = started;
            s_containersStarted = 1;
            s_maintenance = new NpgsqlConnectionStringBuilder(started.GetConnectionString()) { Pooling = false };
        }

        AppDomain.CurrentDomain.ProcessExit += static (_, _) => ReportDiagnostics();

        try
        {
            await BuildTemplateAsync().ConfigureAwait(false);
        }
        catch
        {
            // A failed start must not leak the container: a later test would start a second one.
            if (s_container is not null)
            {
                await s_container.DisposeAsync().ConfigureAwait(false);
                s_container = null;
                s_containersStarted = 0;
            }

            throw;
        }
    }

    private static async Task BuildTemplateAsync()
    {
        long templateStart = Stopwatch.GetTimestamp();
        await ExecuteMaintenanceAsync($"DROP DATABASE IF EXISTS \"{s_templateName}\" WITH (FORCE)").ConfigureAwait(false);
        await ExecuteMaintenanceAsync($"CREATE DATABASE \"{s_templateName}\"").ConfigureAwait(false);

        // Pooling=false on the template: a pooled idle session would make CREATE DATABASE ... TEMPLATE fail.
        string templateConnection = new NpgsqlConnectionStringBuilder(s_maintenance!.ConnectionString) { Database = s_templateName, Pooling = false }.ConnectionString;
        NpgsqlDataSource templateSource = PostgresDataSourceFactory.Create(templateConnection);
        await using (templateSource.ConfigureAwait(false))
        {
            await SqlMigrationRunner.MigrateAsync(templateSource).ConfigureAwait(false);
        }

        NpgsqlConnection.ClearAllPools();

        // Roles are cluster-global: create the login role once, after the baseline created nx_app.
        await ExecuteMaintenanceAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        s_templateMs = (long)Stopwatch.GetElapsedTime(templateStart).TotalMilliseconds;

        await ChooseCloneStrategyAsync().ConfigureAwait(false);
    }

    private static void ReportDiagnostics()
    {
        long mean = s_cloneCount == 0 ? 0 : s_cloneTotalMs / s_cloneCount;
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"[nx-test] {AppDomain.CurrentDomain.FriendlyName}: containers started={s_containersStarted} (external server={s_external}), template build={s_templateMs} ms, probe clone default={s_defaultCloneMs} ms vs FILE_COPY={s_fileCopyCloneMs} ms (using {(s_cloneStrategy.Length == 0 ? "default" : "FILE_COPY")}), template clones={s_cloneCount}, clone mean={mean} ms max={s_cloneMaxMs} ms, waited for the gate={s_gateWaitMs} ms in all, most sessions seen={s_maxSessions}");
        Console.Error.WriteLine(line);
        Console.WriteLine(line);
        AppendLine(Environment.GetEnvironmentVariable(ReportFileVariable), line + Environment.NewLine);
        AppendLine(Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY"), line + Environment.NewLine + Environment.NewLine);
    }

    private static void AppendLine(string? path, string text)
    {
        try
        {
            if (!string.IsNullOrEmpty(path))
            {
                System.IO.File.AppendAllText(path, text);
            }
        }
        catch (System.IO.IOException)
        {
            // diagnostics only
        }
    }

    private static async Task ChooseCloneStrategyAsync()
    {
        s_defaultCloneMs = await TimeCloneAsync(string.Empty).ConfigureAwait(false);
        s_fileCopyCloneMs = await TimeCloneAsync(" STRATEGY = FILE_COPY").ConfigureAwait(false);
        s_cloneStrategy = s_fileCopyCloneMs < s_defaultCloneMs ? " STRATEGY = FILE_COPY" : string.Empty;
    }

    private static async Task<long> TimeCloneAsync(string strategy)
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"t_probe_{s_runToken}_{Interlocked.Increment(ref s_counter)}");
        Stopwatch sw = Stopwatch.StartNew();
        await ExecuteMaintenanceAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{s_templateName}\"{strategy}").ConfigureAwait(false);
        long elapsed = sw.ElapsedMilliseconds;
        await ExecuteMaintenanceAsync($"DROP DATABASE \"{name}\" WITH (FORCE)").ConfigureAwait(false);
        return elapsed;
    }

    private static async Task SweepLeftoversAsync()
    {
        NpgsqlConnection conn = new(s_maintenance!.ConnectionString);
        await using (conn.ConfigureAwait(false))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            System.Collections.Generic.List<string> names = [];
            using (NpgsqlCommand list = new("SELECT datname FROM pg_database WHERE datname LIKE 't\\_%'", conn))
            {
                NpgsqlDataReader reader = await list.ExecuteReaderAsync().ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        string n = reader.GetString(0);
                        if (OwnedDatabaseName().IsMatch(n))
                        {
                            names.Add(n);
                        }
                    }
                }
            }

            foreach (string n in names)
            {
                using NpgsqlCommand drop = new($"DROP DATABASE IF EXISTS \"{n}\" WITH (FORCE)", conn);
                _ = await drop.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    private static void CleanupExternal()
    {
        try
        {
            using NpgsqlConnection conn = new(s_maintenance!.ConnectionString);
            conn.Open();
            foreach (string n in s_created.Keys)
            {
                using NpgsqlCommand drop = new($"DROP DATABASE IF EXISTS \"{n}\" WITH (FORCE)", conn);
                _ = drop.ExecuteNonQuery();
            }

            using NpgsqlCommand tpl = new($"DROP DATABASE IF EXISTS \"{s_templateName}\" WITH (FORCE)", conn);
            _ = tpl.ExecuteNonQuery();
        }
        catch (NpgsqlException)
        {
            // best effort at process exit
        }
    }

    private static async Task ExecuteMaintenanceAsync(string sql)
    {
        NpgsqlConnection conn = new(s_maintenance!.ConnectionString);
        await using (conn.ConfigureAwait(false))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            await SampleSessionsAsync(conn).ConfigureAwait(false);
        }
    }

    // Of all databases on purpose: max_connections is one budget for the whole server.
    private static async Task SampleSessionsAsync(NpgsqlConnection conn)
    {
        using NpgsqlCommand count = new("SELECT count(*) FROM pg_stat_activity WHERE backend_type = 'client backend'", conn);
        long sessions = (long)(await count.ExecuteScalarAsync().ConfigureAwait(false))!;
        long seen = Interlocked.Read(ref s_maxSessions);
        while (sessions > seen)
        {
            long before = Interlocked.CompareExchange(ref s_maxSessions, sessions, seen);
            if (before == seen)
            {
                break;
            }

            seen = before;
        }
    }
}
