// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage;

/// <summary>
/// Per-scope on-disk cache of immutable object bytes stored at <c>media/&lt;scope&gt;/&lt;objectId:N&gt;</c>.
/// Keyed strictly by object id (never by presigned URL). Files are authenticated-encrypted at rest with a key
/// derived from the scope's database key; the cache evicts by total size and idle age, never on sign-out.
/// <see cref="GetPath"/> returns the path of an encrypted file that no decoder or OS handler can open directly.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "SemaphoreSlim never allocates a wait handle here; the public API is intentionally not IDisposable.")]
public sealed class MediaDiskCache
{
    /// <summary>Default per-scope size cap (1 GiB).</summary>
    public const long DefaultMaxBytes = 1L << 30;

    /// <summary>Default idle age after which a file is evicted.</summary>
    public static readonly TimeSpan DefaultMaxAge = TimeSpan.FromDays(90);

    private const double SweepLowWaterFraction = 0.9;
    private static readonly TimeSpan s_recentWriteGrace = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_staleTempAge = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_touchInterval = TimeSpan.FromMinutes(10);

    private static readonly EphemeralScopeKeyStore s_ephemeral = new();
    private static volatile IScopeKeyStore? s_ambient;

    private readonly string _scopeKey;
    private readonly string _directory;
    private readonly IScopeKeyStore? _explicitStore;
    private readonly long _maxBytes;
    private readonly TimeSpan _maxAge;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _sweepLock = new(1, 1);

    /// <summary>What <see cref="Contains"/> answers from. An id that is not listed is looked up on disk once.</summary>
    private readonly ConcurrentDictionary<Guid, bool> _present = new();

    /// <summary>Guards <see cref="_approxBytes"/>, <see cref="_recordedDuringSweep"/> and every change of <see cref="_present"/> that must not cross the end of a sweep.</summary>
    private readonly Lock _stateLock = new();

    /// <summary>Ids that a read or a write recorded since the running sweep began, so its listing is older; null between sweeps.</summary>
    private HashSet<Guid>? _recordedDuringSweep;
    private long _approxBytes;
    private int _startupSweepStarted;
    private volatile Task _startupSweep = Task.CompletedTask;

    /// <summary>Initializes a cache for <paramref name="scopeKey"/> (16 lowercase hex chars) under <paramref name="rootDirectory"/>.</summary>
    public MediaDiskCache(
        string scopeKey,
        string? rootDirectory = null,
        IScopeKeyStore? keyStore = null,
        long maxBytes = DefaultMaxBytes,
        TimeSpan? maxAge = null,
        TimeProvider? time = null)
    {
        if (!IsValidScopeKey(scopeKey))
        {
            throw new ArgumentException("Scope key must be 16 lowercase hex characters.", nameof(scopeKey));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _scopeKey = scopeKey;
        _directory = Path.Combine(rootDirectory ?? ClientStoragePaths.MediaDirectory, scopeKey);
        _explicitStore = keyStore;
        _maxBytes = maxBytes;
        _maxAge = maxAge ?? DefaultMaxAge;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Sets the process-wide key store used by caches created without an explicit one. It must be the instance that
    /// backs the database key (<c>DesktopScopeKeyStore.Create()</c>), never a new <c>FileScopeKeyStore</c>.
    /// </summary>
    public static void UseKeyStore(IScopeKeyStore keyStore)
    {
        ArgumentNullException.ThrowIfNull(keyStore);
        s_ambient = keyStore;
    }

    /// <summary>Returns the (encrypted) cache file path for <paramref name="objectId"/>.</summary>
    public string GetPath(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            throw new ArgumentException("Object id must not be empty.", nameof(objectId));
        }

        return Path.Combine(_directory, objectId.ToString("N"));
    }

    /// <summary>
    /// True when a non-empty cached file exists for <paramref name="objectId"/>. No network, no key access. Answered from
    /// memory after the first question, so a file removed by someone else is noticed by the next read or sweep.
    /// </summary>
    public bool Contains(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            return false;
        }

        this.StartStartupSweep();
        if (!MediaFileCipher.IsAvailable)
        {
            return false;
        }

        if (_present.TryGetValue(objectId, out bool present))
        {
            return present;
        }

        // TryAdd: a write that finished meanwhile knows better than this look at the disk.
        present = this.ExistsOnDisk(objectId);
        _ = _present.TryAdd(objectId, present);
        return present;
    }

    /// <summary>Test seam: runs after a read has looked at the disk and before it records what it saw.</summary>
    internal Action? ReadLookedAtDisk { get; set; }

    /// <summary>Test seam: runs after a sweep has listed the files and before it evicts by size and records what it saw.</summary>
    internal Action? SweepListedFiles { get; set; }

    /// <summary>Reads cached bytes, or <c>null</c> when absent, empty, unreadable or failing authentication.</summary>
    public async Task<byte[]?> TryReadAsync(Guid objectId, CancellationToken ct = default)
    {
        if (objectId == Guid.Empty)
        {
            return null;
        }

        this.StartStartupSweep();
        if (!MediaFileCipher.IsAvailable)
        {
            return null;
        }

        // A read looks at the disk itself, never at the remembered answer.
        bool exists = this.ExistsOnDisk(objectId);
        this.ReadLookedAtDisk?.Invoke();
        if (!exists)
        {
            // Forgotten, not remembered as absent: a write may have finished since the look above.
            this.Forget(objectId);
            return null;
        }

        _ = this.RecordPresent(objectId, addedBytes: 0);

        string path = this.GetPath(objectId);
        byte[]? key = await this.TryGetKeyAsync(ct).ConfigureAwait(false);
        if (key is null)
        {
            return null;
        }

        byte[]? data = null;
        bool corrupt = false;
        try
        {
            FileStream fs = new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 1,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (fs.ConfigureAwait(false))
            {
                data = await MediaFileCipher.DecryptAsync(fs, fs.Length, key, objectId, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or EndOfStreamException)
        {
            corrupt = true;
        }
        catch (IOException)
        {
            this.Forget(objectId);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            this.Forget(objectId);
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        if (corrupt)
        {
            _ = TryDelete(path);
            this.Forget(objectId);
            return null;
        }

        this.Touch(path);
        return data;
    }

    /// <summary>Atomically writes <paramref name="data"/> encrypted (temp file then move). Best effort when no key is available.</summary>
    public async Task WriteAsync(Guid objectId, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        string path = this.GetPath(objectId);
        this.StartStartupSweep();
        if (data.Length == 0 || !MediaFileCipher.IsAvailable)
        {
            return;
        }

        byte[]? key = await this.TryGetKeyAsync(ct).ConfigureAwait(false);
        if (key is null)
        {
            return;
        }

        long written;
        long replaced = 0;
        long approx;
        try
        {
            DirectoryInfo dir = Directory.CreateDirectory(_directory);
            if (!OperatingSystem.IsWindows())
            {
                dir.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            }

            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                FileStreamOptions options = new()
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    Options = FileOptions.Asynchronous,
                    BufferSize = 1,
                };
                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                }

                FileStream fs = new(tmp, options);
                await using (fs.ConfigureAwait(false))
                {
                    await MediaFileCipher.EncryptAsync(fs, data, key, objectId, ct).ConfigureAwait(false);
                    written = fs.Length;
                }

                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                File.SetLastWriteTimeUtc(tmp, _time.GetUtcNow().UtcDateTime);
                FileInfo existing = new(path);
                if (existing.Exists)
                {
                    replaced = existing.Length;
                }

                File.Move(tmp, path, overwrite: true);
                approx = this.RecordPresent(objectId, written - replaced);
            }
            catch
            {
                _ = TryDelete(tmp);
                this.Forget(objectId);
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        if (approx > _maxBytes)
        {
            await this.SweepAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Evicts, within this scope only: stale temp files, legacy plaintext or foreign files, files idle beyond the max age,
    /// then oldest files until the cache is at or below 90% of the size cap. Recently written files are never evicted by size.
    /// The work runs on the thread pool, never on the caller.
    /// </summary>
    public async Task SweepAsync(CancellationToken ct = default)
    {
        await _sweepLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await Task.Run(() => this.SweepCore(ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _sweepLock.Release();
        }
    }

    private void SweepCore(CancellationToken ct)
    {
        lock (_stateLock)
        {
            _recordedDuringSweep = [];
        }

        try
        {
            this.Remember(this.EvictAndList(ct));
        }
        finally
        {
            lock (_stateLock)
            {
                _recordedDuringSweep = null;
            }
        }
    }

    /// <summary>Deletes what has to go and returns the files that stay.</summary>
    private List<FileInfo> EvictAndList(CancellationToken ct)
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        DateTime now = _time.GetUtcNow().UtcDateTime;
        List<FileInfo> kept = [];
        try
        {
            foreach (FileInfo file in new DirectoryInfo(_directory).EnumerateFiles())
            {
                ct.ThrowIfCancellationRequested();
                if (file.Name.EndsWith(".tmp", StringComparison.Ordinal))
                {
                    if (now - file.LastWriteTimeUtc > s_staleTempAge)
                    {
                        _ = TryDelete(file.FullName);
                    }

                    continue;
                }

                if (!IsObjectFileName(file.Name) || IsLegacyPlaintext(file.FullName))
                {
                    _ = this.TryEvict(file);
                    continue;
                }

                if (now - file.LastWriteTimeUtc > _maxAge && this.TryEvict(file))
                {
                    continue;
                }

                kept.Add(file);
            }
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }

        this.SweepListedFiles?.Invoke();

        long total = 0;
        foreach (FileInfo f in kept)
        {
            total += f.Length;
        }

        if (total > _maxBytes)
        {
            long target = (long)(_maxBytes * SweepLowWaterFraction);
            kept.Sort(static (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            for (int i = 0; i < kept.Count && total > target; i++)
            {
                FileInfo f = kept[i];
                if (now - f.LastWriteTimeUtc < s_recentWriteGrace)
                {
                    continue;
                }

                long len = f.Length;
                if (this.TryEvict(f))
                {
                    total -= len;
                    kept.RemoveAt(i--);
                }
            }
        }

        return kept;
    }

    /// <summary>
    /// Takes over what a sweep saw. An id it did not see is forgotten, so the next question looks at the disk again. What a
    /// read or a write recorded since the sweep began is newer than the listing and stays.
    /// </summary>
    private void Remember(List<FileInfo> files)
    {
        Dictionary<Guid, FileInfo> seen = new(files.Count);
        foreach (FileInfo file in files)
        {
            if (Guid.TryParseExact(file.Name, "N", out Guid objectId))
            {
                seen[objectId] = file;
            }
        }

        lock (_stateLock)
        {
            HashSet<Guid> recorded = _recordedDuringSweep!;
            foreach (KeyValuePair<Guid, bool> entry in _present)
            {
                if (!seen.ContainsKey(entry.Key) && !recorded.Contains(entry.Key))
                {
                    _ = _present.TryRemove(entry.Key, out _);
                }
            }

            long total = 0;
            foreach (KeyValuePair<Guid, FileInfo> entry in seen)
            {
                if (!recorded.Contains(entry.Key))
                {
                    _present[entry.Key] = IsLargeEnough(entry.Value.Length);
                    total += entry.Value.Length;
                }
            }

            // The listing may hold an old size for these, or none at all: ask the disk.
            foreach (Guid objectId in recorded)
            {
                FileInfo current = new(this.GetPath(objectId));
                if (current.Exists)
                {
                    total += current.Length;
                }
            }

            _approxBytes = total;
        }
    }

    /// <summary>Records that a read or a write found or put the file of <paramref name="objectId"/>; returns the new size estimate.</summary>
    private long RecordPresent(Guid objectId, long addedBytes)
    {
        lock (_stateLock)
        {
            _present[objectId] = true;
            _ = _recordedDuringSweep?.Add(objectId);
            _approxBytes += addedBytes;
            return _approxBytes;
        }
    }

    /// <summary>Drops the remembered answer after a read or a write found it unsafe; the next question looks at the disk.</summary>
    private void Forget(Guid objectId)
    {
        lock (_stateLock)
        {
            _ = _present.TryRemove(objectId, out _);
            _ = _recordedDuringSweep?.Add(objectId);
        }
    }

    /// <summary>A sweep's own delete. It is newer than any answer recorded for the id before it, so that answer goes now.</summary>
    private bool TryEvict(FileInfo file)
    {
        if (!TryDelete(file.FullName))
        {
            return false;
        }

        if (Guid.TryParseExact(file.Name, "N", out Guid objectId))
        {
            lock (_stateLock)
            {
                _ = _present.TryRemove(objectId, out _);
            }
        }

        return true;
    }

    private bool ExistsOnDisk(Guid objectId)
    {
        FileInfo info = new(this.GetPath(objectId));
        return info.Exists && IsLargeEnough(info.Length);
    }

    private static bool IsLargeEnough(long length) => length > MediaFileCipher.HeaderLength + MediaFileCipher.TagLength;

    private static bool IsObjectFileName(string name)
    {
        if (name.Length != 32)
        {
            return false;
        }

        foreach (char c in name)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLegacyPlaintext(string path)
    {
        try
        {
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[5];
            int read = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return !MediaFileCipher.HasHeader(head[..read]);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return !File.Exists(path);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Touch(string path)
    {
        try
        {
            DateTime now = _time.GetUtcNow().UtcDateTime;
            if (now - File.GetLastWriteTimeUtc(path) > s_touchInterval)
            {
                File.SetLastWriteTimeUtc(path, now);
            }
        }
        catch (IOException)
        {
            // LRU stamp is best effort.
        }
        catch (UnauthorizedAccessException)
        {
            // LRU stamp is best effort.
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A key store failure degrades the best-effort cache to a miss; never to plaintext.")]
    private async Task<byte[]?> TryGetKeyAsync(CancellationToken ct)
    {
        IScopeKeyStore store = _explicitStore ?? s_ambient ?? s_ephemeral;
        try
        {
            byte[] key = await store.GetOrCreateDatabaseKeyAsync(_scopeKey, ct).ConfigureAwait(false);
            if (key is { Length: 32 })
            {
                return key;
            }

            if (key is not null)
            {
                CryptographicOperations.ZeroMemory(key);
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void StartStartupSweep()
    {
        if (Interlocked.CompareExchange(ref _startupSweepStarted, 1, 0) == 0)
        {
            _startupSweep = Task.Run(this.StartupSweepAsync);
        }
    }

    /// <summary>Test seam: completes when the one-time startup sweep started by the first <c>Contains</c>/<c>WriteAsync</c> has finished; <see cref="Task.CompletedTask"/> if none started.</summary>
    internal Task WhenStartupSweepCompletedAsync() => _startupSweep;

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fire-and-forget best-effort sweep must never leak unobserved exceptions.")]
    private async Task StartupSweepAsync()
    {
        try
        {
            await this.SweepAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // best effort
        }
    }

    private static bool IsValidScopeKey(string? scopeKey)
    {
        if (scopeKey is null || scopeKey.Length != 16)
        {
            return false;
        }

        for (int i = 0; i < scopeKey.Length; i++)
        {
            char c = scopeKey[i];
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }
}
