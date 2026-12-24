// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
/// with Keccak-256 checksum drift verification.
/// </summary>
public static class SqlMigrationRunner
{
    private const long MigrationAdvisoryLockId = 78_880_001L;
    private const string ScriptResourcePrefix = "Nx.Infrastructure.Migrations.Scripts.";
    private const string BaselineVersion = "0001_baseline.sql";

    // Npgsql reads 0 as "no limit". A script and the wait for another runner take as long as the data needs; the
    // 30 seconds of the connection string would roll them back on every try. The caller's token still ends them.
    private const int NoCommandTimeout = 0;

    /// <summary>
    /// Applies any pending embedded <c>.sql</c> migrations to the target PostgreSQL database.
    /// </summary>
    /// <exception cref="MigrationFailedException">A script did not apply, or is not the one that was applied.</exception>
    /// <exception cref="MigrationCancelledException">Cancelled while waiting for the lock or in a script.</exception>
    public static async Task MigrateAsync(NpgsqlDataSource dataSource, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        IReadOnlyList<MigrationScript> scripts = LoadEmbeddedScripts();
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
                        await ApplyAsync(conn, script, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException ex)
                    {
                        throw new MigrationCancelledException(script.Version, ex, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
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

    private static async Task ApplyAsync(NpgsqlConnection conn, MigrationScript script, CancellationToken ct)
    {
        NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (tx.ConfigureAwait(false))
        {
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

    private sealed record MigrationScript(string Version, string Sql, byte[] Checksum);
}
