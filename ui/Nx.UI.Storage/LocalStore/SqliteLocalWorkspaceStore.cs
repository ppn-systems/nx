// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// SQLite-backed <see cref="ILocalWorkspaceStore"/>: one database file per account scope, one connection and one writer.
/// The file is never deleted by this class (sign-out keeps local data).
/// </summary>
public sealed partial class SqliteLocalWorkspaceStore : ILocalWorkspaceStore
{
    private const int PurgeBatchSize = 5000;

    /// <summary>Selects expired message ids; served by the partial <c>ix_messages_expiry</c> index.</summary>
    internal const string ExpiredIdsSql = "SELECT message_id FROM messages WHERE expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now LIMIT $limit";
    private static readonly TimeSpan s_purgeInterval = TimeSpan.FromMinutes(15);

    private readonly SqliteConnection _connection;
    private readonly TimeProvider _time;
    private readonly LocalStoreWorkQueue _queue;
    private int _disposeRequested;
    private bool _disposed;

    /// <remarks>Read and written only on the worker thread.</remarks>
    private long _nextPurgeAtUnixMs;

    private SqliteLocalWorkspaceStore(string scopeKey, SqliteConnection connection, TimeProvider time, long nextPurgeAtUnixMs)
    {
        _nextPurgeAtUnixMs = nextPurgeAtUnixMs; // the open path just purged one batch
        this.ScopeKey = scopeKey;
        _connection = connection;
        _time = time;
        _queue = new LocalStoreWorkQueue(scopeKey);
    }

    /// <summary>Managed thread id of the dedicated SQLite worker. Exists for tests.</summary>
    public int WorkerThreadId => _queue.WorkerThreadId;

    /// <inheritdoc />
    public string ScopeKey { get; }

    /// <summary>Opens (creating and migrating when needed) the workspace database of a scope.</summary>
    /// <param name="scopeKey">16 lowercase hex characters.</param>
    /// <param name="databasePath">Optional explicit database path (tests); defaults to the scope's standard path.</param>
    /// <param name="time">Optional clock used for message expiry.</param>
    /// <param name="databaseKey">Optional raw 32-byte key; when given the file is encrypted (plaintext files are encrypted in place, unreadable ones moved aside).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="LocalStoreSchemaTooNewException">The file was written by a newer app version; it is left untouched.</exception>
    /// <exception cref="SqliteException">The database could not be opened or migrated.</exception>
    /// <exception cref="System.IO.IOException">The database file or directory could not be accessed.</exception>
    public static async Task<SqliteLocalWorkspaceStore> OpenAsync(
        string scopeKey,
        string? databasePath = null,
        TimeProvider? time = null,
        byte[]? databaseKey = null,
        CancellationToken ct = default)
    {
        string standardPath = ClientStoragePaths.GetWorkspaceDatabasePath(scopeKey); // validates the key in both cases
        string path = databasePath ?? standardPath;
        SqliteConnection connection = await LocalStoreDatabaseOpener.OpenAsync(path, databaseKey, ct).ConfigureAwait(false);

        try
        {
            await ExecuteAsync(connection, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;", ct).ConfigureAwait(false);
            await LocalStoreMigrator.MigrateAsync(connection, ct).ConfigureAwait(false);
            try
            {
                _ = await PurgeExpiredAsync(connection, (time ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds(), ct).ConfigureAwait(false);
            }
            catch (SqliteException)
            {
                // A failed purge must not block opening; the next write or call retries.
            }
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        TimeProvider clock = time ?? TimeProvider.System;
        return new SqliteLocalWorkspaceStore(scopeKey, connection, clock, clock.GetUtcNow().ToUnixTimeMilliseconds() + (long)s_purgeInterval.TotalMilliseconds);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) == 1)
        {
            return;
        }

        await _queue.CompleteAsync().ConfigureAwait(false);

        _disposed = true;
        await _connection.DisposeAsync().ConfigureAwait(false);
    }

    private static string Id(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private async Task<SqliteTransaction> BeginAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return (SqliteTransaction)await _connection.BeginTransactionAsync(ct).ConfigureAwait(false);
    }

    private SqliteCommand Command(string sql, SqliteTransaction? tx = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd;
    }
}
