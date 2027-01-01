// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>
/// Replaces a damaged workspace database with a new one that holds the drafts and unsent messages still readable. The
/// damaged file is set aside, never deleted; one set-aside file per scope is kept, the newest.
/// </summary>
internal static class LocalStoreRecovery
{
    private const int SqliteCorrupt = 11; // SQLITE_CORRUPT
    private const int SqliteNotADb = 26; // SQLITE_NOTADB
    private const int SqliteError = 1; // SQLITE_ERROR, "no such table" among others

    internal const string MarkerSuffix = ".damaged";
    internal const string ReplacementSuffix = ".new";
    private const string SetAsideSuffix = ".unreadable-";

    private static readonly string[] s_files = [string.Empty, "-wal", "-shm"];

    public static bool IsDamaged(Exception error) => error is SqliteException { SqliteErrorCode: SqliteCorrupt };

    /// <summary>Remembers on disk that a running store met damage, so that the next open replaces the file.</summary>
    public static void Mark(string path)
    {
        try
        {
            using FileStream marker = new(path + MarkerSuffix, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The same damage is met again, and marked then.
        }
    }

    /// <summary>Before an open: finishes a replacement cut short, and replaces a file that was marked.</summary>
    /// <exception cref="IOException">
    /// A replacement cut short cannot be finished now. Nothing may be opened at <paramref name="path"/> then: a new file
    /// would be read together with the side files of the old one.
    /// </exception>
    public static async Task PrepareAsync(string path, byte[]? key, CancellationToken ct)
    {
        if (File.Exists(path) && File.Exists(path + MarkerSuffix))
        {
            _ = await TryReplaceAsync(path, key, ct).ConfigureAwait(false);
        }

        // The new file is written whole before the old one is set aside, so it is complete when the old one is gone.
        if (!File.Exists(path) && File.Exists(path + ReplacementSuffix))
        {
            FinishSwap(path);
        }
    }

    /// <summary>
    /// Builds the new database beside the damaged one, then swaps them. False, with the old file in place, when it is
    /// locked, written by a newer version, or the new file cannot be written (a full disk). False also when the swap
    /// stops halfway on a file that will not move; <see cref="PrepareAsync"/> finishes it.
    /// </summary>
    public static async Task<bool> TryReplaceAsync(string path, byte[]? key, CancellationToken ct, TimeProvider? time = null)
    {
        string fresh = path + ReplacementSuffix;
        Mark(path);
        try
        {
            Delete(fresh);
            Carried? carried = await ReadCarriedAsync(path, key, ct).ConfigureAwait(false);
            if (carried is null)
            {
                return false;
            }

            await WriteAsync(fresh, key, carried, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            TryDelete(fresh);
            return false;
        }

        try
        {
            SetAside(path, time);
            FinishSwap(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The new file stays: it may be all that stands between the old side files and an empty database.
            return false;
        }

        return true;
    }

    /// <summary>Moves the database and its side files away and drops any set aside before.</summary>
    public static void SetAside(string path, TimeProvider? time = null)
    {
        string suffix = NewSuffix(time);
        foreach (string extra in s_files)
        {
            string source = path + extra;
            if (File.Exists(source))
            {
                File.Move(source, path + suffix + extra, overwrite: true);
            }
        }

        Prune(path, suffix);
    }

    private static string NewSuffix(TimeProvider? time)
        => SetAsideSuffix + (time ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    // The old database is gone and the new one waits. Side files still under the old name follow the one set aside:
    // left here, they would be read into the new file.
    private static void FinishSwap(string path)
    {
        string[] left = [.. s_files.Skip(1).Where(extra => File.Exists(path + extra))];
        if (left.Length > 0)
        {
            string suffix = NewestSetAsideSuffix(path) ?? NewSuffix(null);
            foreach (string extra in left)
            {
                File.Move(path + extra, path + suffix + extra, overwrite: true);
            }

            Prune(path, suffix);
        }

        // Before the move: a marker left beside the new file would have it replaced, and the damaged one dropped.
        File.Delete(path + MarkerSuffix);
        File.Move(path + ReplacementSuffix, path);
    }

    private static string? NewestSetAsideSuffix(string path)
    {
        string full = Path.GetFullPath(path);
        string prefix = Path.GetFileName(full) + SetAsideSuffix;
        long newest = -1;
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(full)!, prefix + "*"))
        {
            // Only the database itself has a name that ends in the number.
            if (long.TryParse(Path.GetFileName(file)[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out long at))
            {
                newest = Math.Max(newest, at);
            }
        }

        return newest < 0 ? null : SetAsideSuffix + newest.ToString(CultureInfo.InvariantCulture);
    }

    private static void Prune(string path, string suffix)
    {
        string full = Path.GetFullPath(path);
        string name = Path.GetFileName(full);
        foreach (string older in Directory.GetFiles(Path.GetDirectoryName(full)!, name + SetAsideSuffix + "*"))
        {
            string kept = name + suffix;
            string found = Path.GetFileName(older);
            if (found != kept && found != kept + "-wal" && found != kept + "-shm")
            {
                TryDelete(older);
            }
        }
    }

    // Null when the file must stay as it is. Anything but damage (locked, full disk, I/O) is thrown and keeps it too.
    private static async Task<Carried?> ReadCarriedAsync(string path, byte[]? key, CancellationToken ct)
    {
        Carried carried = new([], []);
        if (!File.Exists(path))
        {
            return carried;
        }

        SqliteConnection? connection = await OpenForReadingAsync(path, key, ct).ConfigureAwait(false);
        if (connection is null)
        {
            return carried;
        }

        await using (connection.ConfigureAwait(false))
        {
            await ExpectUnlockedAsync(connection, ct).ConfigureAwait(false);
            if (await ReadVersionAsync(connection, ct).ConfigureAwait(false) > LocalStoreSchema.CurrentVersion)
            {
                return null;
            }

            await CopyAsync(
                connection,
                "SELECT room_id FROM drafts ORDER BY room_id",
                "SELECT payload FROM drafts WHERE room_id = $key",
                static value => JsonSerializer.Deserialize(value, LocalStoreJsonContext.Default.RoomDraftState) is not null,
                carried.Drafts,
                ct).ConfigureAwait(false);
            await CopyAsync(
                connection,
                "SELECT key FROM kv WHERE key >= 'kept:' AND key < 'kept;' ORDER BY key",
                "SELECT value FROM kv WHERE key = $key",
                static value => JsonSerializer.Deserialize(value, LocalStoreJsonContext.Default.KeptMessage) is not null,
                carried.Kept,
                ct).ConfigureAwait(false);
        }

        return carried;
    }

    private static async Task<SqliteConnection?> OpenForReadingAsync(string path, byte[]? key, CancellationToken ct)
    {
        // A file from before encryption is still plain, so it is tried without the key as well.
        return await TryOpenForReadingAsync(path, key, ct).ConfigureAwait(false)
            ?? (key is null ? null : await TryOpenForReadingAsync(path, null, ct).ConfigureAwait(false));
    }

    private static async Task<SqliteConnection?> TryOpenForReadingAsync(string path, byte[]? key, CancellationToken ct)
    {
        SqliteConnection? opened = null;
        try
        {
            opened = await LocalStoreDatabaseOpener.OpenRawAsync(path, key, ct).ConfigureAwait(false);
            _ = await ReadVersionAsync(opened, ct).ConfigureAwait(false);
            using SqliteCommand probe = opened.CreateCommand();
            probe.CommandText = "SELECT count(*) FROM sqlite_master";
            probe.CommandTimeout = 1;
            _ = await probe.ExecuteScalarAsync(ct).ConfigureAwait(false);
            SqliteConnection readable = opened;
            opened = null;
            return readable;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADb)
        {
            return null;
        }
        finally
        {
            if (opened is not null)
            {
                await opened.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task ExpectUnlockedAsync(SqliteConnection connection, CancellationToken ct)
    {
        try
        {
            using SqliteCommand lockIt = connection.CreateCommand();
            lockIt.CommandText = "BEGIN IMMEDIATE; ROLLBACK";
            lockIt.CommandTimeout = 1;
            _ = await lockIt.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADb)
        {
            // Damage is what brought us here.
        }
    }

    private static async Task<long> ReadVersionAsync(SqliteConnection connection, CancellationToken ct)
    {
        using SqliteCommand read = connection.CreateCommand();
        read.CommandText = "PRAGMA user_version";
        read.CommandTimeout = 1;
        return await read.ExecuteScalarAsync(ct).ConfigureAwait(false) is long version ? version : 0;
    }

    // Keys first, from both ends, then each row on its own: one bad page or row loses only what is on it.
    private static async Task CopyAsync(
        SqliteConnection connection,
        string keysSql,
        string rowSql,
        Func<string, bool> readable,
        Dictionary<string, string> into,
        CancellationToken ct)
    {
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (string sql in (string[])[keysSql, keysSql + " DESC"])
        {
            try
            {
                using SqliteCommand list = connection.CreateCommand();
                list.CommandText = sql;
                list.CommandTimeout = 1;
                using SqliteDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    _ = keys.Add(reader.GetString(0));
                }
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADb or SqliteError)
            {
                // What was listed before the damage stays.
            }
        }

        foreach (string key in keys)
        {
            try
            {
                using SqliteCommand row = connection.CreateCommand();
                row.CommandText = rowSql;
                row.CommandTimeout = 1;
                _ = row.Parameters.AddWithValue("$key", key);
                if (await row.ExecuteScalarAsync(ct).ConfigureAwait(false) is string value && readable(value))
                {
                    into[key] = value;
                }
            }
            catch (Exception ex) when (ex is JsonException or SqliteException { SqliteErrorCode: SqliteCorrupt or SqliteNotADb })
            {
                // This one row is lost.
            }
        }
    }

    private static async Task WriteAsync(string path, byte[]? key, Carried carried, CancellationToken ct)
    {
        SqliteConnection connection = await LocalStoreDatabaseOpener.OpenAsync(path, key, ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await LocalStoreMigrator.MigrateAsync(connection, ct).ConfigureAwait(false);
            foreach ((string sql, Dictionary<string, string> rows) in new[]
            {
                ("INSERT INTO drafts(room_id, payload) VALUES($key, $value)", carried.Drafts),
                ("INSERT INTO kv(key, value) VALUES($key, $value)", carried.Kept),
            })
            {
                foreach ((string rowKey, string value) in rows)
                {
                    using SqliteCommand insert = connection.CreateCommand();
                    insert.CommandText = sql;
                    _ = insert.Parameters.AddWithValue("$key", rowKey);
                    _ = insert.Parameters.AddWithValue("$value", value);
                    _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }
        }
    }

    private static void Delete(string path)
    {
        foreach (string extra in s_files.Append("-journal"))
        {
            File.Delete(path + extra);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Cleaning up is best effort.")]
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
            // What stays is written over or removed the next time.
        }
    }

    private sealed record Carried(Dictionary<string, string> Drafts, Dictionary<string, string> Kept);
}
