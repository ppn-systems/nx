// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Npgsql;

namespace Nx.Infrastructure.Migrations;

/// <summary>
/// AOT-safe embedded SQL migration runner serialized by a PostgreSQL advisory lock
/// with Keccak-256 checksum drift verification. A statement waits for each lock for a short time only: behind a waiting
/// statement every later reader of the table waits too, so a refused script is rolled back and tried again later. The
/// limit holds for each lock, not for each try: a script keeps the locks it already has while it waits for the next one.
/// </summary>
public static class SqlMigrationRunner
{
    private const long MigrationAdvisoryLockId = 78_880_001L;
    private const string ScriptResourcePrefix = "Nx.Infrastructure.Migrations.Scripts.";
    private const string BaselineVersion = "0001_baseline.sql";

    // Npgsql reads 0 as "no limit". A script and the wait for another runner take as long as the data needs; the
    // 30 seconds of the connection string would roll them back on every try. The caller's token still ends them.
    private const int NoCommandTimeout = 0;

    private const string LockTimeoutSql = "SELECT set_config('lock_timeout', $1, true);";

    private const string WaitedForSql =
        "SELECT coalesce(relation::regclass::text, locktype) FROM pg_locks WHERE pid = $1 AND NOT granted LIMIT 1;";

    // Ten minutes, for the whole run from its first refusal, outlasts an ordinary backup of a small installation and ends
    // before the deploy script stops the migration (7/8 of its 900 seconds).
    private static readonly MigrationLockWaits s_lockWaits = new(
        LockTimeout: TimeSpan.FromSeconds(2),
        Pause: TimeSpan.FromSeconds(5),
        GiveUpAfter: TimeSpan.FromMinutes(10));

    /// <summary>
    /// Applies any pending embedded <c>.sql</c> migrations to the target PostgreSQL database.
    /// </summary>
    /// <exception cref="MigrationFailedException">A script did not apply, or is not the one that was applied.</exception>
    /// <exception cref="MigrationCancelledException">Cancelled while waiting for the lock or in a script.</exception>
    public static Task MigrateAsync(NpgsqlDataSource dataSource, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        return ApplyPendingAsync(dataSource, LoadEmbeddedScripts(), s_lockWaits, ct);
    }

    internal static async Task ApplyPendingAsync(
        NpgsqlDataSource dataSource,
        IReadOnlyList<MigrationScript> scripts,
        MigrationLockWaits waits,
        CancellationToken ct)
    {
        if (scripts.Count == 0)
        {
            return;
        }

        NpgsqlConnection conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using (NpgsqlCommand lockCmd = new("SELECT pg_advisory_lock($1);", conn))
            {
                lockCmd.CommandTimeout = NoCommandTimeout;
                _ = lockCmd.Parameters.AddWithValue(MigrationAdvisoryLockId);
                try
                {
                    _ = await lockCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException ex)
                {
                    throw new MigrationCancelledException(scriptName: null, ex, ct);
                }
            }

            try
            {
                using (NpgsqlCommand tableCmd = new(
                    """
                    CREATE TABLE IF NOT EXISTS schema_migrations (
                        version         text PRIMARY KEY,
                        checksum        bytea NOT NULL,
                        applied_at      timestamptz NOT NULL DEFAULT now()
                    );
                    """,
                    conn))
                {
                    _ = await tableCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                Dictionary<string, byte[]> applied = await LoadAppliedMigrationsAsync(conn, ct).ConfigureAwait(false);

                // Fail closed before any script runs: a history without the baseline was produced by the pre-baseline
                // scripts and cannot be adopted safely (CREATE TABLE IF NOT EXISTS never adds missing columns).
                if (applied.Count > 0 && !applied.ContainsKey(BaselineVersion))
                {
                    throw new LegacyMigrationHistoryException(
                        "schema_migrations records migrations but not '0001_baseline.sql': this database was created by the pre-baseline migration scripts and cannot be upgraded in place. Recreate the database (see docs/deploy/README.md, section 'Gộp migration thành một baseline').");
                }

                // One limit for the whole run: it counts from the first refusal of any script.
                long? firstRefusal = null;
                for (int i = 0; i < scripts.Count; i++)
                {
                    MigrationScript script = scripts[i];
                    if (applied.TryGetValue(script.Version, out byte[]? existingChecksum))
                    {
                        if (!BitwiseOperations.FixedTimeEquals(existingChecksum, script.Checksum))
                        {
                            throw new MigrationFailedException(
                                script.Version,
                                new InvalidOperationException(
                                    $"Migration '{script.Version}' checksum mismatch. Existing schema was modified outside forward-only migrations."));
                        }

                        continue;
                    }

                    try
                    {
                        firstRefusal = await ApplyWithRetriesAsync(dataSource, conn, script, waits, firstRefusal, ct)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException ex)
                    {
                        throw new MigrationCancelledException(script.Version, ex, ct);
                    }
                    catch (Exception ex) when (ex is not (OperationCanceledException or MigrationFailedException))
                    {
                        throw new MigrationFailedException(script.Version, ex);
                    }
                }
            }
            finally
            {
                await UnlockAsync(conn).ConfigureAwait(false);
            }
        }
    }

    // A refused attempt is rolled back before the pause, so only the advisory lock of the runner stays held.
    // Returns when the run was first refused, or null when it has not been.
    private static async Task<long?> ApplyWithRetriesAsync(
        NpgsqlDataSource dataSource,
        NpgsqlConnection conn,
        MigrationScript script,
        MigrationLockWaits waits,
        long? firstRefusal,
        CancellationToken ct)
    {
        string? waitedFor = null;
        while (true)
        {
            try
            {
                Task attempt = ApplyAsync(conn, script, waits.LockTimeout, ct);

                // A lock timeout does not say what was locked, so look while a new try waits.
                if (firstRefusal is not null)
                {
                    TimeSpan interval = waits.LockTimeout / 4;
                    waitedFor = await WatchAsync(dataSource, conn.ProcessID, attempt, interval).ConfigureAwait(false) ?? waitedFor;
                }

                await attempt.ConfigureAwait(false);
                return firstRefusal;
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected)
            {
                firstRefusal ??= TimeProvider.System.GetTimestamp();
                TimeSpan waited = TimeProvider.System.GetElapsedTime(firstRefusal.Value);
                if (waited + waits.Pause >= waits.GiveUpAfter)
                {
                    throw new MigrationFailedException(script.Version, waitedFor ?? "unknown", waited, ex);
                }
            }

            await Task.Delay(waits.Pause, ct).ConfigureAwait(false);
        }
    }

    // What the session of the migration waits for, or null when it was not seen waiting. Only a diagnosis: a failure to
    // look never ends the migration, and the attempt is left to its own end.
    private static async Task<string?> WatchAsync(NpgsqlDataSource dataSource, int processId, Task attempt, TimeSpan interval)
    {
        string? waitedFor = null;
        while (!attempt.IsCompleted)
        {
            // Ends with the attempt or after the interval. The caller awaits the attempt and sees its failure.
            await attempt.WaitAsync(interval).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (attempt.IsCompleted)
            {
                break;
            }

            try
            {
                using NpgsqlCommand cmd = dataSource.CreateCommand(WaitedForSql);
                _ = cmd.Parameters.AddWithValue(processId);
                waitedFor = await cmd.ExecuteScalarAsync().ConfigureAwait(false) as string ?? waitedFor;
            }
            catch (NpgsqlException)
            {
                break;
            }
        }

        return waitedFor;
    }

    private static async Task ApplyAsync(NpgsqlConnection conn, MigrationScript script, TimeSpan lockTimeout, CancellationToken ct)
    {
        NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (tx.ConfigureAwait(false))
        {
            // Local to the transaction: the wait for another runner has no limit.
            using (NpgsqlCommand limitCmd = new(LockTimeoutSql, conn, tx))
            {
                string milliseconds = ((long)lockTimeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
                _ = limitCmd.Parameters.AddWithValue(milliseconds);
                _ = await limitCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand execCmd = new(script.Sql, conn, tx))
            {
                execCmd.CommandTimeout = NoCommandTimeout;
                _ = await execCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand recordCmd = new(
                "INSERT INTO schema_migrations (version, checksum) VALUES ($1, $2);",
                conn,
                tx))
            {
                recordCmd.CommandTimeout = NoCommandTimeout;
                _ = recordCmd.Parameters.AddWithValue(script.Version);
                _ = recordCmd.Parameters.AddWithValue(script.Checksum);
                _ = await recordCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            // Sent as a command because NpgsqlTransaction.CommitAsync keeps the time limit of the connection string,
            // and deferred work of a script runs here.
            using NpgsqlCommand commitCmd = new("COMMIT;", conn, tx);
            commitCmd.CommandTimeout = NoCommandTimeout;
            _ = await commitCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task UnlockAsync(NpgsqlConnection conn)
    {
        try
        {
            using NpgsqlCommand unlockCmd = new("SELECT pg_advisory_unlock($1);", conn);
            _ = unlockCmd.Parameters.AddWithValue(MigrationAdvisoryLockId);
            _ = await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            // This runs while the first failure may be on its way out, and on a lost connection it cannot succeed.
            // The server frees the lock when the session ends.
        }
    }

    private static async Task<Dictionary<string, byte[]>> LoadAppliedMigrationsAsync(
        NpgsqlConnection conn,
        CancellationToken ct)
    {
        Dictionary<string, byte[]> applied = new(StringComparer.Ordinal);
        using NpgsqlCommand cmd = new("SELECT version, checksum FROM schema_migrations;", conn);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                string version = reader.GetString(0);
                byte[] checksum = await reader.GetFieldValueAsync<byte[]>(1, ct).ConfigureAwait(false);
                applied[version] = checksum;
            }
        }

        return applied;
    }

    private static IReadOnlyList<MigrationScript> LoadEmbeddedScripts()
    {
        Assembly assembly = typeof(SqlMigrationRunner).Assembly;
        string[] resourceNames =
        [
            .. assembly.GetManifestResourceNames()
                .Where(static n => n.StartsWith(ScriptResourcePrefix, StringComparison.Ordinal)
                    && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static n => n, StringComparer.Ordinal),
        ];

        List<MigrationScript> scripts = new(resourceNames.Length);
        for (int i = 0; i < resourceNames.Length; i++)
        {
            string resourceName = resourceNames[i];
            using Stream stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded migration resource '{resourceName}'.");
            using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string sql = reader.ReadToEnd();
            byte[] checksum = Keccak256.HashData(Encoding.UTF8.GetBytes(sql));
            string version = resourceName[ScriptResourcePrefix.Length..];
            scripts.Add(new MigrationScript(version, sql, checksum));
        }

        return scripts;
    }

    internal sealed record MigrationScript(string Version, string Sql, byte[] Checksum);

    /// <summary>How long one statement waits for a lock, and how the runner tries a refused script again.</summary>
    internal readonly record struct MigrationLockWaits(TimeSpan LockTimeout, TimeSpan Pause, TimeSpan GiveUpAfter);
}
