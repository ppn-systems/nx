// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// SQLite-backed <see cref="ILocalWorkspaceStore"/>: one database file per account scope, one connection and one writer.
/// The file is never deleted by this class (sign-out keeps local data).
/// </summary>
public sealed class SqliteLocalWorkspaceStore : ILocalWorkspaceStore
{
    private static readonly Lazy<bool> s_providerInitialized = new(static () =>
    {
        SQLitePCL.Batteries_V2.Init();
        return true;
    });

    private const int SqliteNotADb = 26; // SQLITE_NOTADB
    private const int PurgeBatchSize = 5000;

    /// <summary>Selects expired message ids; served by the partial <c>ix_messages_expiry</c> index.</summary>
    internal const string ExpiredIdsSql = "SELECT message_id FROM messages WHERE expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now LIMIT $limit";
    private static readonly TimeSpan s_purgeInterval = TimeSpan.FromMinutes(15);

    private readonly SqliteConnection _connection;
    private readonly TimeProvider _time;
    private readonly Channel<Func<Task>> _queue = Channel.CreateUnbounded<Func<Task>>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false, AllowSynchronousContinuations = false });
    private readonly TaskCompletionSource _workerDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _worker;
    private int _disposeRequested;
    private bool _disposed;
    private int _workerThreadId;

    /// <remarks>Read and written only on the worker thread.</remarks>
    private long _nextPurgeAtUnixMs;

    private SqliteLocalWorkspaceStore(string scopeKey, SqliteConnection connection, TimeProvider time, long nextPurgeAtUnixMs)
    {
        this._nextPurgeAtUnixMs = nextPurgeAtUnixMs; // the open path just purged one batch
        this.ScopeKey = scopeKey;
        _connection = connection;
        _time = time;
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._worker = new Thread(() => this.WorkerLoop(started))
        {
            IsBackground = true,
            Name = "Nx.LocalStore." + scopeKey,
        };
        this._worker.Start();
        started.Task.GetAwaiter().GetResult();
    }

    /// <summary>Managed thread id of the dedicated SQLite worker. Exists for tests.</summary>
    public int WorkerThreadId => this._workerThreadId;

    private void WorkerLoop(TaskCompletionSource started)
    {
        this._workerThreadId = Environment.CurrentManagedThreadId;
        _ = started.TrySetResult();
        try
        {
            // No SynchronizationContext on this thread: awaits inside work items continue on the worker.
            IAsyncEnumerator<Func<Task>> items = this._queue.Reader.ReadAllAsync().GetAsyncEnumerator();
            while (items.MoveNextAsync().AsTask().GetAwaiter().GetResult())
            {
                Func<Task> item = items.Current;
                try
                {
                    item().GetAwaiter().GetResult();
                }
#pragma warning disable CA1031 // The worker must survive any single work item.
                catch (Exception)
#pragma warning restore CA1031
                {
                    // Work items report their own outcome through their TaskCompletionSource.
                }
            }
        }
        finally
        {
            _ = this._workerDone.TrySetResult();
        }
    }

    private Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> body, CancellationToken ct)
    {
        TaskCompletionSource<T> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (ct.IsCancellationRequested)
        {
            _ = tcs.TrySetCanceled(ct);
            return tcs.Task;
        }

        CancellationTokenRegistration registration = ct.CanBeCanceled
            ? ct.Register(static state => ((TaskCompletionSource<T>)state!).TrySetCanceled(), tcs)
            : default;

        async Task Item()
        {
            try
            {
                if (tcs.Task.IsCompleted || ct.IsCancellationRequested)
                {
                    _ = tcs.TrySetCanceled(ct);
                    return;
                }

                T result = await body(ct).ConfigureAwait(false);
                _ = tcs.TrySetResult(result);
            }
            catch (OperationCanceledException ex)
            {
                _ = tcs.TrySetCanceled(ex.CancellationToken);
            }
#pragma warning disable CA1031 // The exception is relayed to the caller through the task.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _ = tcs.TrySetException(ex);
            }
            finally
            {
                await registration.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (!this._queue.Writer.TryWrite(Item))
        {
            _ = registration.Unregister();
            throw new ObjectDisposedException(nameof(SqliteLocalWorkspaceStore));
        }

        return tcs.Task;
    }

    private Task RunAsync(Func<CancellationToken, Task> body, CancellationToken ct)
        => this.RunAsync<bool>(async workerCt =>
        {
            await body(workerCt).ConfigureAwait(false);
            return true;
        }, ct);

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

        SqliteConnection connection = await OpenKeyedAsync(path, databaseKey, ct).ConfigureAwait(false);

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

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

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        return this.RunAsync<IReadOnlyList<ConversationRoomItem>>(async workerCt =>
        {
            List<ConversationRoomItem> result = [];
            using SqliteCommand cmd = this.Command("SELECT payload FROM rooms ORDER BY sort_key DESC, room_id");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                ConversationRoomItem? room = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ConversationRoomItem);
                if (room is not null)
                {
                    result.Add(room);
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task ReplaceRoomsAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            HashSet<string> keep = new(StringComparer.Ordinal);
            foreach (ConversationRoomItem room in rooms)
            {
                _ = keep.Add(Id(room.RoomId));
            }

            List<string> existing = [];
            using (SqliteCommand list = this.Command("SELECT room_id FROM rooms", tx))
            using (SqliteDataReader reader = await list.ExecuteReaderAsync(workerCt).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
                {
                    existing.Add(reader.GetString(0));
                }
            }

            foreach (string roomId in existing)
            {
                if (!keep.Contains(roomId))
                {
                    await this.DeleteRoomRowsAsync(roomId, tx, workerCt).ConfigureAwait(false);
                }
            }

            await this.UpsertRoomsCoreAsync(rooms, tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            await this.UpsertRoomsCoreAsync([room], tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            await this.DeleteRoomRowsAsync(Id(roomId), tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return this.RunAsync<IReadOnlyList<ChatMessageItem>>(async workerCt =>
        {
            List<ChatMessageItem> result = [];
            using SqliteCommand cmd = this.Command(
                """
                SELECT payload FROM messages
                WHERE room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
                ORDER BY room_seq DESC LIMIT $limit
                """);
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            _ = cmd.Parameters.AddWithValue("$now", this._time.GetUtcNow().ToUnixTimeMilliseconds());
            _ = cmd.Parameters.AddWithValue("$limit", limit);
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                ChatMessageItem? message = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ChatMessageItem);
                if (message is not null)
                {
                    result.Add(message);
                }
            }

            result.Reverse();
            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default)
    {
        return this.RunAsync<long?>(async workerCt =>
        {
            using SqliteCommand cmd = this.Command(
                """
                SELECT room_seq FROM messages
                WHERE room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
                ORDER BY room_seq DESC LIMIT 1
                """);
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            _ = cmd.Parameters.AddWithValue("$now", this._time.GetUtcNow().ToUnixTimeMilliseconds());
            object? value = await cmd.ExecuteScalarAsync(workerCt).ConfigureAwait(false);
            return value is long l ? l : null;
        }, ct);
    }

    /// <inheritdoc />
    public Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            await this.UpsertMessagesCoreAsync(roomId, messages, tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return this.RunAsync<bool>(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            await this.UpsertMessagesCoreAsync(roomId, [message], tx, workerCt).ConfigureAwait(false);

            long current;
            using (SqliteCommand read = this.Command("SELECT highest_mod_seq FROM room_sync_state WHERE room_id = $room", tx))
            {
                _ = read.Parameters.AddWithValue("$room", Id(roomId));
                object? value = await read.ExecuteScalarAsync(workerCt).ConfigureAwait(false);
                current = value is long l ? l : 0L;
            }

            bool advanced = message.ModSeq == current + 1;
            if (advanced)
            {
                using SqliteCommand write = this.Command(
                    """
                    INSERT INTO room_sync_state(room_id, highest_mod_seq) VALUES($room, $seq)
                    ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)
                    """,
                    tx);
                _ = write.Parameters.AddWithValue("$room", Id(roomId));
                _ = write.Parameters.AddWithValue("$seq", message.ModSeq);
                _ = await write.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
            return advanced;
        }, ct);
    }

    /// <inheritdoc />
    public Task ReplaceRoomMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            using (SqliteCommand delete = this.Command("DELETE FROM messages WHERE room_id = $room", tx))
            {
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await this.UpsertMessagesCoreAsync(roomId, messages, tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            if (replaceRoomMessages)
            {
                using SqliteCommand delete = this.Command("DELETE FROM messages WHERE room_id = $room", tx);
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await this.UpsertMessagesCoreAsync(roomId, messages, tx, workerCt).ConfigureAwait(false);

            if (messages.Count > 0)
            {
                long maxModSeq = messages[0].ModSeq;
                for (int i = 1; i < messages.Count; i++)
                {
                    if (messages[i].ModSeq > maxModSeq)
                    {
                        maxModSeq = messages[i].ModSeq;
                    }
                }

                using SqliteCommand cursor = this.Command(
                    """
                    INSERT INTO room_sync_state(room_id, highest_mod_seq) VALUES($room, $seq)
                    ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)
                    """,
                    tx);
                _ = cursor.Parameters.AddWithValue("$room", Id(roomId));
                _ = cursor.Parameters.AddWithValue("$seq", maxModSeq);
                _ = await cursor.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default)
    {
        return this.RunAsync<long>(async workerCt =>
        {
            using SqliteCommand cmd = this.Command("SELECT highest_mod_seq FROM room_sync_state WHERE room_id = $room");
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            object? value = await cmd.ExecuteScalarAsync(workerCt).ConfigureAwait(false);
            return value is long l ? l : 0L;
        }, ct);
    }

    /// <inheritdoc />
    public Task SetHighestModSeqAsync(Guid roomId, long modSeq, CancellationToken ct = default)
    {
        return this.RunAsync(async workerCt =>
        {
            using SqliteCommand cmd = this.Command(
                """
                INSERT INTO room_sync_state(room_id, highest_mod_seq) VALUES($room, $seq)
                ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)
                """);
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            _ = cmd.Parameters.AddWithValue("$seq", modSeq);
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        return this.RunAsync<IReadOnlyList<ConversationMemberItem>>(async workerCt =>
        {
            List<ConversationMemberItem> result = [];
            using SqliteCommand cmd = this.Command("SELECT payload FROM members WHERE room_id = $room ORDER BY ordinal");
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                ConversationMemberItem? member = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ConversationMemberItem);
                if (member is not null)
                {
                    result.Add(member);
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(members);
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            List<ConversationMemberItem> unique = LastOccurrenceWins.Collapse(members, static m => m.MemberId);
            HashSet<string> keep = new(StringComparer.Ordinal);
            foreach (ConversationMemberItem item in unique)
            {
                _ = keep.Add(Id(item.MemberId));
            }

            List<string> existing = [];
            using (SqliteCommand list = this.Command("SELECT member_id FROM members WHERE room_id = $room", tx))
            {
                _ = list.Parameters.AddWithValue("$room", Id(roomId));
                using SqliteDataReader reader = await list.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
                while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
                {
                    existing.Add(reader.GetString(0));
                }
            }

            using (SqliteCommand delete = this.Command("DELETE FROM members WHERE room_id = $room AND member_id = $member", tx))
            {
                SqliteParameter deleteRoom = delete.Parameters.Add("$room", SqliteType.Text);
                SqliteParameter deleteMember = delete.Parameters.Add("$member", SqliteType.Text);
                deleteRoom.Value = Id(roomId);
                foreach (string memberId in existing)
                {
                    if (!keep.Contains(memberId))
                    {
                        deleteMember.Value = memberId;
                        _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                    }
                }
            }

            using SqliteCommand insert = this.Command(
                "INSERT INTO members(room_id, member_id, ordinal, payload) VALUES($room, $member, $ordinal, $payload) " +
                "ON CONFLICT(room_id, member_id) DO UPDATE SET ordinal = excluded.ordinal, payload = excluded.payload " +
                "WHERE members.ordinal <> excluded.ordinal OR members.payload <> excluded.payload",
                tx);
            SqliteParameter room = insert.Parameters.Add("$room", SqliteType.Text);
            SqliteParameter member = insert.Parameters.Add("$member", SqliteType.Text);
            SqliteParameter ordinal = insert.Parameters.Add("$ordinal", SqliteType.Integer);
            SqliteParameter payload = insert.Parameters.Add("$payload", SqliteType.Text);
            room.Value = Id(roomId);
            for (int i = 0; i < unique.Count; i++)
            {
                ConversationMemberItem item = unique[i];
                member.Value = Id(item.MemberId);
                ordinal.Value = i;
                payload.Value = JsonSerializer.Serialize(item with { AvatarBytes = null }, LocalStoreJsonContext.Default.ConversationMemberItem);
                _ = await insert.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
    {
        return this.RunAsync<IReadOnlyList<ConversationLabelItem>>(async workerCt =>
        {
            List<ConversationLabelItem> result = [];
            using SqliteCommand cmd = this.Command("SELECT payload FROM labels ORDER BY ordinal");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                ConversationLabelItem? label = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ConversationLabelItem);
                if (label is not null)
                {
                    result.Add(label);
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labels);
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            List<ConversationLabelItem> unique = LastOccurrenceWins.Collapse(labels, static l => l.LabelId);
            HashSet<string> keep = new(StringComparer.Ordinal);
            foreach (ConversationLabelItem item in unique)
            {
                _ = keep.Add(Id(item.LabelId));
            }

            List<string> existing = [];
            using (SqliteCommand list = this.Command("SELECT label_id FROM labels", tx))
            using (SqliteDataReader reader = await list.ExecuteReaderAsync(workerCt).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
                {
                    existing.Add(reader.GetString(0));
                }
            }

            using (SqliteCommand delete = this.Command("DELETE FROM labels WHERE label_id = $label", tx))
            {
                SqliteParameter deleteLabel = delete.Parameters.Add("$label", SqliteType.Text);
                foreach (string labelId in existing)
                {
                    if (!keep.Contains(labelId))
                    {
                        deleteLabel.Value = labelId;
                        _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                    }
                }
            }

            using SqliteCommand insert = this.Command(
                "INSERT INTO labels(label_id, ordinal, payload) VALUES($label, $ordinal, $payload) " +
                "ON CONFLICT(label_id) DO UPDATE SET ordinal = excluded.ordinal, payload = excluded.payload " +
                "WHERE labels.ordinal <> excluded.ordinal OR labels.payload <> excluded.payload",
                tx);
            SqliteParameter label = insert.Parameters.Add("$label", SqliteType.Text);
            SqliteParameter ordinal = insert.Parameters.Add("$ordinal", SqliteType.Integer);
            SqliteParameter payload = insert.Parameters.Add("$payload", SqliteType.Text);
            for (int i = 0; i < unique.Count; i++)
            {
                ConversationLabelItem item = unique[i];
                label.Value = Id(item.LabelId);
                ordinal.Value = i;
                payload.Value = JsonSerializer.Serialize(item, LocalStoreJsonContext.Default.ConversationLabelItem);
                _ = await insert.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default)
    {
        return this.RunAsync<IReadOnlyDictionary<Guid, RoomDraftState>>(async workerCt =>
        {
            Dictionary<Guid, RoomDraftState> result = [];
            using SqliteCommand cmd = this.Command("SELECT room_id, payload FROM drafts");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                RoomDraftState? draft = JsonSerializer.Deserialize(reader.GetString(1), LocalStoreJsonContext.Default.RoomDraftState);
                if (draft is not null && Guid.TryParse(reader.GetString(0), out Guid roomId))
                {
                    result[roomId] = draft;
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
    {
        return this.RunAsync(async workerCt =>
        {
            if (draft is null || (string.IsNullOrWhiteSpace(draft.Text) && draft.QuoteReply is null))
            {
                using SqliteCommand delete = this.Command("DELETE FROM drafts WHERE room_id = $room");
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                return;
            }

            using SqliteCommand upsert = this.Command(
                "INSERT OR REPLACE INTO drafts(room_id, payload) VALUES($room, $payload)");
            _ = upsert.Parameters.AddWithValue("$room", Id(roomId));
            _ = upsert.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(draft, LocalStoreJsonContext.Default.RoomDraftState));
            _ = await upsert.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
    {
        return this.RunAsync<IReadOnlyDictionary<Guid, string>>(async workerCt =>
        {
            Dictionary<Guid, string> result = [];
            using SqliteCommand cmd = this.Command("SELECT message_id, local_path FROM saved_attachments");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                if (Guid.TryParse(reader.GetString(0), out Guid messageId))
                {
                    result[messageId] = reader.GetString(1);
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        return this.RunAsync(async workerCt =>
        {
            using SqliteCommand cmd = this.Command(
                "INSERT OR REPLACE INTO saved_attachments(message_id, local_path) VALUES($message, $path)");
            _ = cmd.Parameters.AddWithValue("$message", Id(messageId));
            _ = cmd.Parameters.AddWithValue("$path", localPath);
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        return this.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            using (SqliteCommand attachments = this.Command("DELETE FROM saved_attachments WHERE message_id = $message", tx))
            {
                _ = attachments.Parameters.AddWithValue("$message", Id(messageId));
                _ = await attachments.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            using (SqliteCommand delete = this.Command("DELETE FROM messages WHERE message_id = $message AND room_id = $room", tx))
            {
                _ = delete.Parameters.AddWithValue("$message", Id(messageId));
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) == 1)
        {
            return;
        }

        _ = this._queue.Writer.TryComplete();
        await this._workerDone.Task.ConfigureAwait(false);

        this._disposed = true;
        await this._connection.DisposeAsync().ConfigureAwait(false);
    }

    private static string Id(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes one batch (at most 5000) of expired messages and their <c>saved_attachments</c> rows.
    /// The predicate is identical to the one <see cref="LoadMessagesAsync"/> hides rows with. It never deletes files
    /// and never changes <c>room_sync_state</c>.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The number of messages deleted.</returns>
    public Task<int> PurgeExpiredAsync(CancellationToken ct = default)
        => this.RunAsync(async workerCt =>
        {
            long now = this._time.GetUtcNow().ToUnixTimeMilliseconds();
            int deleted = await PurgeExpiredAsync(this._connection, now, workerCt).ConfigureAwait(false);
            this._nextPurgeAtUnixMs = deleted >= PurgeBatchSize ? now : now + (long)s_purgeInterval.TotalMilliseconds;
            return deleted;
        }, ct);

    internal static async Task<int> PurgeExpiredAsync(SqliteConnection connection, long nowUnixMs, CancellationToken ct)
    {
        SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);

        async Task<int> RunAsync(string sql, bool bind)
        {
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            if (bind)
            {
                _ = cmd.Parameters.AddWithValue("$now", nowUnixMs);
                _ = cmd.Parameters.AddWithValue("$limit", PurgeBatchSize);
            }

            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        _ = await RunAsync("CREATE TEMP TABLE IF NOT EXISTS purge_ids(message_id TEXT PRIMARY KEY) WITHOUT ROWID", false).ConfigureAwait(false);
        _ = await RunAsync("DELETE FROM purge_ids", false).ConfigureAwait(false);
        _ = await RunAsync("INSERT INTO purge_ids " + ExpiredIdsSql, true).ConfigureAwait(false);
        _ = await RunAsync("DELETE FROM saved_attachments WHERE message_id IN (SELECT message_id FROM purge_ids)", false).ConfigureAwait(false);
        int deleted = await RunAsync("DELETE FROM messages WHERE message_id IN (SELECT message_id FROM purge_ids)", false).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return deleted;
    }

    private async Task PurgeIfDueAsync(CancellationToken ct)
    {
        long now = this._time.GetUtcNow().ToUnixTimeMilliseconds();
        if (now < this._nextPurgeAtUnixMs)
        {
            return;
        }

        try
        {
            int deleted = await PurgeExpiredAsync(this._connection, now, ct).ConfigureAwait(false);
            this._nextPurgeAtUnixMs = deleted >= PurgeBatchSize ? now : now + (long)s_purgeInterval.TotalMilliseconds;
        }
        catch (SqliteException)
        {
            // A failed purge never fails the caller's committed write.
        }
    }

    private async Task<SqliteTransaction> BeginAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        return (SqliteTransaction)await this._connection.BeginTransactionAsync(ct).ConfigureAwait(false);
    }

    private SqliteCommand Command(string sql, SqliteTransaction? tx = null)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        SqliteCommand cmd = this._connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd;
    }

    private async Task UpsertRoomsCoreAsync(IReadOnlyList<ConversationRoomItem> rooms, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command(
            """
            INSERT INTO rooms(room_id, sort_key, payload) VALUES($room, $sort, $payload)
            ON CONFLICT(room_id) DO UPDATE SET sort_key = excluded.sort_key, payload = excluded.payload
            WHERE rooms.sort_key <> excluded.sort_key OR rooms.payload <> excluded.payload
            """,
            tx);
        SqliteParameter room = cmd.Parameters.Add("$room", SqliteType.Text);
        SqliteParameter sort = cmd.Parameters.Add("$sort", SqliteType.Integer);
        SqliteParameter payload = cmd.Parameters.Add("$payload", SqliteType.Text);
        foreach (ConversationRoomItem item in rooms)
        {
            room.Value = Id(item.RoomId);
            sort.Value = item.LastActivityAtUtc.ToUnixTimeMilliseconds();
            payload.Value = JsonSerializer.Serialize(item with { AvatarBytes = null }, LocalStoreJsonContext.Default.ConversationRoomItem);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task UpsertMessagesCoreAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command(
            """
            INSERT INTO messages(message_id, room_id, room_seq, mod_seq, expires_at_unix_ms, payload)
            VALUES($message, $room, $seq, $mod, $exp, $payload)
            ON CONFLICT(message_id) DO UPDATE SET
                room_id = excluded.room_id, room_seq = excluded.room_seq, mod_seq = excluded.mod_seq,
                expires_at_unix_ms = excluded.expires_at_unix_ms, payload = excluded.payload
            WHERE excluded.mod_seq >= messages.mod_seq
                AND (excluded.payload <> messages.payload OR excluded.mod_seq <> messages.mod_seq
                    OR excluded.room_seq <> messages.room_seq OR excluded.expires_at_unix_ms <> messages.expires_at_unix_ms
                    OR excluded.room_id <> messages.room_id)
            """,
            tx);
        SqliteParameter message = cmd.Parameters.Add("$message", SqliteType.Text);
        SqliteParameter room = cmd.Parameters.Add("$room", SqliteType.Text);
        SqliteParameter seq = cmd.Parameters.Add("$seq", SqliteType.Integer);
        SqliteParameter mod = cmd.Parameters.Add("$mod", SqliteType.Integer);
        SqliteParameter exp = cmd.Parameters.Add("$exp", SqliteType.Integer);
        SqliteParameter payload = cmd.Parameters.Add("$payload", SqliteType.Text);
        room.Value = Id(roomId);
        foreach (StoredMessage stored in messages)
        {
            ChatMessageItem item = stored.Message;
            message.Value = Id(item.MessageId);
            seq.Value = item.RoomSeq;
            mod.Value = stored.ModSeq;
            exp.Value = stored.ExpiresAtUnixMs;
            payload.Value = JsonSerializer.Serialize(StripBytes(item), LocalStoreJsonContext.Default.ChatMessageItem);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task DeleteRoomRowsAsync(string roomId, SqliteTransaction tx, CancellationToken ct)
    {
        foreach (string table in (string[])["rooms", "messages", "members", "drafts", "room_sync_state"])
        {
            using SqliteCommand cmd = this.Command($"DELETE FROM {table} WHERE room_id = $room", tx);
            _ = cmd.Parameters.AddWithValue("$room", roomId);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    internal static ChatMessageItem StripBytes(ChatMessageItem item)
        => item.Attachment is { ImageBytes: not null } attachment
            ? item with { Attachment = attachment with { ImageBytes = null } }
            : item;
}
