// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Database;
using Nalix.Database.Abstractions.Schema;
using Nalix.Database.Queries;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// The <see cref="ILocalWorkspaceStore"/>. On disk it is one folder per account scope with one writer, and every engine
/// call runs on the store's own queue; the folder is never deleted by this class (sign-out keeps local data). In memory
/// (<see cref="OpenInMemory(string, TimeProvider?)"/>) it has no folder, log, key or checkpoint, and every call has run
/// when it returns.
/// </summary>
public sealed partial class DiskLocalWorkspaceStore : ILocalWorkspaceStore
{
    // Empty for a store in memory.
    private readonly string _folder;
    private readonly LocalStoreSettings _settings;
    private readonly TimeProvider _time;
    private readonly IDisposable? _hold;
    private readonly bool _isInMemory;
    private readonly LocalStoreRunner _queue;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposeRequested;

    // Kept to build the engine again after a fault; the engine holds a copy of it all the while anyway.
    private readonly byte[]? _key;

    // The four below are used on the queue only. No source means that a rebuild failed.
    private StoreSource? _source;
    private bool _faulty;
    private bool _damaged;
    private long _nextPurgeAtUnixMs;

    // No folder is a store in memory.
    private DiskLocalWorkspaceStore(string scopeKey, string? folder, byte[]? key, LocalStoreSettings settings, StoreSource source, IDisposable? hold)
    {
        this.ScopeKey = scopeKey;
        _isInMemory = folder is null;
        _folder = folder ?? string.Empty;
        _key = key;
        _settings = settings;
        _time = settings.Time;
        _source = source;
        _hold = hold;
        _checkpointTimer = _isInMemory
            ? null
            : _time.CreateTimer(static state => ((DiskLocalWorkspaceStore)state!).QueueCheckpoint(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _queue = _isInMemory ? new LocalStoreInlineRunner(this.NoteFailure) : new LocalStoreWorkQueue(scopeKey, this.NoteFailure);
        this.Trimming = this.TrimAsync(_trimStop.Token);
    }

    /// <inheritdoc />
    public string ScopeKey { get; }

    /// <summary>Tests only: the engine the store writes into.</summary>
    internal DatabaseDataSource Engine => this.Source.Data;

    /// <summary>Completes when the store is closed and holds no file.</summary>
    public Task Closed => _closed.Task;

    /// <summary>Opens, creating when needed, the store of a scope.</summary>
    /// <param name="scopeKey">16 lowercase hex characters.</param>
    /// <param name="storeDirectory">Optional store folder; defaults to the scope's standard one.</param>
    /// <param name="time">Optional clock used for message expiry and checkpoints.</param>
    /// <param name="databaseKey">The raw 32-byte key; without one nothing is encrypted (tests only). The caller zeroes its copy.</param>
    /// <param name="mediaDirectory">
    /// The media cache of the scope, emptied once for each new store: no stored row names what is in it. With the standard
    /// folder it defaults to the scope's own.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <remarks>
    /// A damaged store is set aside and a new one takes its place with the drafts, kept messages and saved paths that can
    /// still be read. The opening waits for an earlier store of the same folder in this process to close.
    /// </remarks>
    /// <exception cref="Nalix.Database.Abstractions.Exceptions.DatabaseException">The store cannot be used; nothing was moved or deleted.</exception>
    /// <exception cref="IOException">The folder is busy or the disk is full; nothing was moved or deleted.</exception>
    public static Task<DiskLocalWorkspaceStore> OpenAsync(
        string scopeKey,
        string? storeDirectory = null,
        TimeProvider? time = null,
        byte[]? databaseKey = null,
        string? mediaDirectory = null,
        CancellationToken ct = default)
        => OpenAsync(scopeKey, storeDirectory, databaseKey, mediaDirectory, new LocalStoreSettings { Time = time ?? TimeProvider.System }, ct);

    internal static async Task<DiskLocalWorkspaceStore> OpenAsync(
        string scopeKey,
        string? storeDirectory,
        byte[]? databaseKey,
        string? mediaDirectory,
        LocalStoreSettings settings,
        CancellationToken ct = default)
    {
        string standard = ClientStoragePaths.GetStoreDirectory(scopeKey); // validates the key in both cases
        string folder = storeDirectory ?? standard;
        string? media = mediaDirectory ?? (storeDirectory is null ? Path.Combine(ClientStoragePaths.MediaDirectory, scopeKey) : null);
        byte[]? key = (byte[]?)databaseKey?.Clone();
        IDisposable? hold = null;
        DiskLocalWorkspaceStore? store = null;
        try
        {
            hold = await StoreRegistry.HoldAsync(folder, ct).ConfigureAwait(false);

            // Off the caller's thread: opening reads the disk.
            StoreSource source = await Task.Run(() => StoreOpener.OpenAsync(folder, key, settings, ct), ct).ConfigureAwait(false);
            store = new DiskLocalWorkspaceStore(scopeKey, folder, key, settings, source, hold);
            await store.PrepareAsync(media, ct).ConfigureAwait(false);
            return store;
        }
        catch
        {
            if (store is not null)
            {
                await store.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                Zero(key);
                hold?.Dispose();
            }

            throw;
        }
    }

    /// <summary>
    /// Opens a store that lives in memory only and starts empty. Nothing of it reaches a disk, every call has run when it
    /// returns, and disposing it drops everything it holds.
    /// </summary>
    /// <param name="scopeKey">Scope key reported by <see cref="ScopeKey"/>.</param>
    /// <param name="time">Optional clock used for message expiry.</param>
    public static DiskLocalWorkspaceStore OpenInMemory(string scopeKey = "0000000000000000", TimeProvider? time = null)
    {
        LocalStoreSettings settings = new() { Time = time ?? TimeProvider.System };
        DiskLocalWorkspaceStore store = new(scopeKey, null, null, settings, StoreEngine.BuildInMemory(settings), null);

        // As an opening on disk does: the next purge is due a quarter of an hour from now.
        store.PurgeNow();
        return store;
    }

    // Before the store is handed out.
    private Task PrepareAsync(string? mediaDirectory, CancellationToken ct)
        => _queue.RunAsync(workerCt =>
        {
            if (this.HasReplayedLog())
            {
                _checkpoints.NoteReplayedLog(_time.GetUtcNow());
            }

            if (mediaDirectory is not null && !this.Read(static s => s.Table<Guid, MarkRow>().ContainsKey(RowKeys.MediaEmptied)))
            {
                EmptyMediaCache(mediaDirectory, _time);
                long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
                this.Write(w => w.Put(new MarkRow { Id = RowKeys.MediaEmptied, AtUnixMs = now }));
            }

            this.PurgeNow();
            this.ArmCheckpoint();
            return Task.CompletedTask;
        }, ct);

    private static void EmptyMediaCache(string directory, TimeProvider time)
    {
        try
        {
            MediaDiskCache.ClearAll(directory, time);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What cannot be deleted does not stop the opening.
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) == 1)
        {
            await this.Closed.ConfigureAwait(false);
            return;
        }

        try
        {
            // First, so that no further batch is queued: an account's data must close in time.
            await _trimStop.CancelAsync().ConfigureAwait(false);
            if (_checkpointTimer is not null)
            {
                await _checkpointTimer.DisposeAsync().ConfigureAwait(false);
            }

            Task last = _queue.RunAsync(workerCt =>
            {
                this.CheckpointIfWantedOnLeave();
                return Task.CompletedTask;
            }, CancellationToken.None);
            await _queue.CompleteAsync().ConfigureAwait(false);
            await last.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            // A trim that failed has nothing to tell the one who closes: the engine is closed all the same.
            await this.Trimming.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _trimStop.Dispose();
            _source?.Dispose();
            _source = null;
        }
        finally
        {
            Zero(_key);
            _hold?.Dispose();
            _ = _closed.TrySetResult();
        }
    }

    private static void Zero(byte[]? key)
    {
        if (key is not null)
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private StoreSource Source => _source ?? throw new IOException("The local store is not available.");

    private T Read<T>(Func<ReadOnlySnapshot, T> read) => this.Source.Data.Read(read);

    // One transaction. What it wrote counts towards the next checkpoint once it is committed.
    private void Write(Action<StoreWrite> body)
    {
        StoreWrite? done = null;
        try
        {
            _ = this.Source.Data.ExecuteTransaction(tx =>
            {
                done = new StoreWrite(tx);
                body(done);
            });
        }
        catch (Exception ex) when (ex is not IOException and not UnauthorizedAccessException and not OperationCanceledException
            && !StoreEngine.IsDamage(ex))
        {
            // Nothing that is expected: the engine is built again before the next call.
            _faulty = true;
            throw;
        }

        // A store in memory has no file that a checkpoint would clean.
        if (!_isInMemory && done is { Rows: > 0 } or { Erased: true })
        {
            _checkpoints.NoteWrite(done.Rows, done.Removed, done.Erased, _time.GetUtcNow());
            this.ArmCheckpoint();
        }
    }

    // Told on the worker thread of whatever a work item failed with.
    private void NoteFailure(Exception error)
    {
        if (StoreEngine.IsDamage(error))
        {
            // Found by a read or a checkpoint: a later start would open the folder without noticing. Every later
            // checkpoint would fail too.
            _damaged = true;
            MarkDamaged(_folder);
        }
        else if (error is IOException or UnauthorizedAccessException)
        {
            _checkpoints.NoteFailure(_time.GetUtcNow());
            this.ArmCheckpoint();
        }
        else if (error is InvalidOperationException and not ObjectDisposedException)
        {
            // The engine refuses further work.
            _faulty = true;
        }

        // A failed transaction is rolled back, and a new engine in memory would start empty: drafts and kept messages
        // would be gone.
        if (_faulty && !_isInMemory)
        {
            this.Rebuild();
        }
    }

    private void Rebuild()
    {
        _faulty = false;
        _source?.Dispose();
        _source = null;
        try
        {
            _source = StoreEngine.Build(_folder, _key, _settings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (StoreEngine.IsDamage(ex))
            {
                MarkDamaged(_folder);
            }
        }
    }

    private static void MarkDamaged(string folder)
    {
        try
        {
            File.WriteAllBytes(folder + StoreOpener.DamageMarkSuffix, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next read that meets the damage tries again.
        }
    }

    private static IReadOnlyList<Guid> Keys<TRow>(RangeQuery<TRow, (Guid, long)> rows, Func<TRow, Guid> key)
        where TRow : struct, IKeyedTableRow<TRow, Guid>
    {
        List<Guid> keys = [];
        foreach (TRow row in rows)
        {
            keys.Add(key(row));
        }

        return keys;
    }

    // Every message row of a room, the highest sequence first.
    private static RangeQuery<MessageRow, (Guid, long)> RoomMessages(TableSet<Guid, MessageRow> table, Guid roomId)
        => table.WhereRange(MessageRow.IndexByRoomIdAndOrder, (roomId, long.MinValue), (roomId, long.MaxValue), true, true);

    private static RangeQuery<MessageRow, (Guid, long)> RoomMessages(ReadTableSet<Guid, MessageRow> table, Guid roomId)
        => table.WhereRange(MessageRow.IndexByRoomIdAndOrder, (roomId, long.MinValue), (roomId, long.MaxValue), true, true);
}
