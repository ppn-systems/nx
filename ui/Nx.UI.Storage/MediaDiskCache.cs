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
using Nx.UI.Core.Storage;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore.ScopeKeys;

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

    // Raised by every clear, so that each cache forgets what it remembers of the disk.
    private static int s_clears;

    // The files that are not kept on this device again, asked by every cache of the process.
    private static readonly ConcurrentDictionary<Guid, bool> s_forgotten = new();
    private int _clearsSeen = Volatile.Read(ref s_clears);

    private readonly string _scopeKey;
    private readonly string _directory;
    private readonly IScopeKeyStore? _explicitStore;
    private readonly long _maxBytes;
    private readonly TimeSpan _maxAge;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _sweepLock = new(1, 1);

    /// <summary>What <see cref="Contains"/> answers from. An id that is not listed is looked up on disk once.</summary>
    private readonly ConcurrentDictionary<Guid, bool> _present = new();

    /// <summary>Orders recording "present" against dropping an entry after a delete, so a deleted file is not recorded.</summary>
    private readonly Lock _presentLock = new();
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
    /// backs the database key (<c>DesktopScopeKeyStoreFactory.Create()</c>), never a new <c>FileScopeKeyStore</c>.
    /// </summary>
    public static void UseKeyStore(IScopeKeyStore keyStore)
    {
        ArgumentNullException.ThrowIfNull(keyStore);
        s_ambient = keyStore;
    }

    /// <summary>
    /// Deletes the cached copies of every scope under <paramref name="rootDirectory"/>; all of them can be downloaded
    /// again. A file that is still being written is left, and a file that cannot be deleted now stays.
    /// </summary>
    public static void ClearAll(string? rootDirectory = null, TimeProvider? time = null, CancellationToken ct = default)
    {
        string root = rootDirectory ?? ClientStoragePaths.MediaDirectory;
        if (!Directory.Exists(root))
        {
            return;
        }

        DateTime now = (time ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        EnumerationOptions everything = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (FileInfo file in new DirectoryInfo(root).EnumerateFiles("*", everything))
        {
            ct.ThrowIfCancellationRequested();
            if (!file.Name.EndsWith(".tmp", StringComparison.Ordinal) || now - file.LastWriteTimeUtc > s_staleTempAge)
            {
                _ = TryDelete(file.FullName);
            }
        }

        _ = Interlocked.Increment(ref s_clears);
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

        int clears = Volatile.Read(ref s_clears);
        if (Interlocked.Exchange(ref _clearsSeen, clears) != clears)
        {
            _present.Clear();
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

    /// <summary>Test seam: runs after a sweep has listed the files and before it evicts by size and ends.</summary>
    internal Action? SweepListedFiles { get; set; }

    /// <summary>Reads cached bytes, or <c>null</c> when absent, empty, unreadable or failing authentication.</summary>
    public async Task<byte[]?> TryReadAsync(Guid objectId, CancellationToken ct = default)
    {
        if (objectId == Guid.Empty || s_forgotten.ContainsKey(objectId))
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
            _ = _present.TryRemove(objectId, out _);
            return null;
        }

        this.RecordIfOnDisk(objectId);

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
            _ = _present.TryRemove(objectId, out _);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            _ = _present.TryRemove(objectId, out _);
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        if (corrupt)
        {
            _ = TryDelete(path);
            this.DropAfterDelete(objectId);
            return null;
        }

        this.Touch(path);
        return data;
    }

    /// <summary>
    /// Atomically writes <paramref name="data"/> encrypted (temp file then move). Best effort: without a key, or when the
    /// disk does not take the file, nothing is cached and the call succeeds. A cancellation still throws.
    /// </summary>
    public async Task WriteAsync(Guid objectId, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        string path = this.GetPath(objectId);
        this.StartStartupSweep();
        if (data.Length == 0 || !MediaFileCipher.IsAvailable || s_forgotten.ContainsKey(objectId))
        {
            return;
        }

        byte[]? key = await this.TryGetKeyAsync(ct).ConfigureAwait(false);
        if (key is null)
        {
            return;
        }

        try
        {
            await this.StoreAsync(objectId, path, data, key, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A full or read-only disk costs the cached copy, never the transfer that carried the bytes.
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private async Task StoreAsync(Guid objectId, string path, byte[] data, byte[] key, CancellationToken ct)
    {
        long written;
        long replaced = 0;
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
            this.RecordIfOnDisk(objectId);
            // Looked at after the move: a removal learned during the write either sees the file or is seen here.
            if (s_forgotten.ContainsKey(objectId))
            {
                this.Drop(objectId);
            }
        }
        catch
        {
            _ = TryDelete(tmp);
            _ = _present.TryRemove(objectId, out _);
            throw;
        }

        long approx = Interlocked.Add(ref _approxBytes, written - replaced);
        if (approx > _maxBytes)
        {
            await this.SweepAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Removes the copy of <paramref name="objectId"/> and takes none in from now on, so that a download that is under
    /// way does not bring it back. For a file that was taken away: recalled or removed by an administrator.
    /// </summary>
    public void Forget(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            return;
        }

        _ = s_forgotten.TryAdd(objectId, true);
        this.Drop(objectId);
    }

    /// <summary>Removes the copy of <paramref name="objectId"/>; it can be downloaded again.</summary>
    public void Drop(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            return;
        }

        _ = TryDelete(this.GetPath(objectId));
        this.DropAfterDelete(objectId);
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
        // What writes add from here on is not in the listing below, so it stays on top of the sweep's total.
        long before = Interlocked.Read(ref _approxBytes);
        if (!Directory.Exists(_directory))
        {
            _present.Clear();
            _ = Interlocked.Add(ref _approxBytes, -before);
            return;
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
            _present.Clear();
            _ = Interlocked.Add(ref _approxBytes, -before);
            return;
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

        this.Remember(kept);
        _ = Interlocked.Add(ref _approxBytes, total - before);
    }

    /// <summary>
    /// Forgets every id a sweep did not see, so the next question looks at the disk again. A sweep never records an answer:
    /// its listing may be older than what a read or a write has found since.
    /// </summary>
    private void Remember(List<FileInfo> files)
    {
        HashSet<Guid> seen = new(files.Count);
        foreach (FileInfo file in files)
        {
            if (Guid.TryParseExact(file.Name, "N", out Guid objectId))
            {
                _ = seen.Add(objectId);
            }
        }

        foreach (KeyValuePair<Guid, bool> entry in _present)
        {
            if (!seen.Contains(entry.Key))
            {
                _ = _present.TryRemove(entry.Key, out _);
            }
        }
    }

    /// <summary>Records "present" only while the file is still there: an eviction may have come since it was found or moved in.</summary>
    private void RecordIfOnDisk(Guid objectId)
    {
        lock (_presentLock)
        {
            if (this.ExistsOnDisk(objectId))
            {
                _present[objectId] = true;
            }
            else
            {
                _ = _present.TryRemove(objectId, out _);
            }
        }
    }

    private void DropAfterDelete(Guid objectId)
    {
        lock (_presentLock)
        {
            _ = _present.TryRemove(objectId, out _);
        }
    }

    private bool TryEvict(FileInfo file)
    {
        if (!TryDelete(file.FullName))
        {
            return false;
        }

        if (Guid.TryParseExact(file.Name, "N", out Guid objectId))
        {
            this.DropAfterDelete(objectId);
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
