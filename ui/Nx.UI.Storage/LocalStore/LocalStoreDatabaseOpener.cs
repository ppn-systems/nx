// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// Opens and keys a workspace database file. Plaintext files are encrypted in place when a key is given;
/// unreadable files are moved aside, never deleted.
/// </summary>
internal static class LocalStoreDatabaseOpener
{
    private static readonly Lazy<bool> s_providerInitialized = new(static () =>
    {
        SQLitePCL.Batteries_V2.Init();
        return true;
    });

    private const int SqliteNotADb = 26; // SQLITE_NOTADB

    /// <summary>Creates the directory when needed, opens the database and restricts file permissions.</summary>
    /// <param name="path">Database file path.</param>
    /// <param name="key">Optional raw 32-byte key.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>An open connection owned by the caller.</returns>
    public static async Task<SqliteConnection> OpenAsync(string path, byte[]? key, CancellationToken ct)
    {
        _ = s_providerInitialized.Value;

        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        SqliteConnection connection = await OpenKeyedAsync(path, key, ct).ConfigureAwait(false);
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<SqliteConnection> OpenRawAsync(string path, byte[]? key, CancellationToken ct)
    {
        SqliteConnectionStringBuilder builder = new()
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        };

        SqliteConnection connection = new(builder.ToString());
        try
        {
            await connection.OpenAsync(ct).ConfigureAwait(false);
            if (key is not null)
            {
                // Raw 32-byte key: must be the first statement on the connection.
                await ExecuteAsync(connection, "PRAGMA hexkey = '" + Convert.ToHexString(key) + "'", ct).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<bool> TryVerifyAsync(SqliteConnection connection, CancellationToken ct)
    {
        try
        {
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master";
            _ = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteNotADb)
        {
            return false;
        }
    }

    private static async Task<SqliteConnection> OpenKeyedAsync(string path, byte[]? key, CancellationToken ct)
    {
        if (key is null)
        {
            return await OpenRawAsync(path, null, ct).ConfigureAwait(false);
        }

        bool existing = File.Exists(path) && new FileInfo(path).Length > 0;

        SqliteConnection keyed = await OpenRawAsync(path, key, ct).ConfigureAwait(false);
        if (!existing || await TryVerifyAsync(keyed, ct).ConfigureAwait(false))
        {
            return keyed;
        }

        await keyed.DisposeAsync().ConfigureAwait(false);

        // Not readable with the key: is it a plaintext database from before encryption was enabled?
        bool converted = await TryEncryptPlaintextAsync(path, key, ct).ConfigureAwait(false);

        if (converted)
        {
            SqliteConnection reopened = await OpenRawAsync(path, key, ct).ConfigureAwait(false);
            if (await TryVerifyAsync(reopened, ct).ConfigureAwait(false))
            {
                return reopened;
            }

            await reopened.DisposeAsync().ConfigureAwait(false);
        }

        // Wrong or lost key: keep the bytes for forensics, start fresh (the server is the source of truth).
        MoveAside(path);
        return await OpenRawAsync(path, key, ct).ConfigureAwait(false);
    }

    private static async Task<bool> TryEncryptPlaintextAsync(string path, byte[] key, CancellationToken ct)
    {
        SqliteConnection plain = await OpenRawAsync(path, null, ct).ConfigureAwait(false);
        await using ConfiguredAsyncDisposable scope = plain.ConfigureAwait(false);
        try
        {
            if (!await TryVerifyAsync(plain, ct).ConfigureAwait(false))
            {
                return false;
            }

            await ExecuteAsync(plain, "PRAGMA journal_mode=DELETE", ct).ConfigureAwait(false);
            await ExecuteAsync(plain, "PRAGMA hexrekey = '" + Convert.ToHexString(key) + "'", ct).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteNotADb)
        {
            return false;
        }
    }

    private static void MoveAside(string path)
    {
        string suffix = ".unreadable-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        foreach (string extra in new[] { string.Empty, "-wal", "-shm" })
        {
            string source = path + extra;
            if (File.Exists(source))
            {
                File.Move(source, path + suffix + extra, overwrite: true);
            }
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
