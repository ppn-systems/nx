// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// File-backed <see cref="IScopeKeyStore"/>: <c>scopes/&lt;scopeKey&gt;/db.key</c>, optionally wrapped by protect/unprotect hooks (DPAPI on Windows).
/// A key is created only when the file does not exist; an existing file that cannot be read or decoded throws
/// <see cref="ScopeKeyUnavailableException"/> and is never replaced. Concurrent creators are serialized by an OS-level
/// exclusive lock on <c>db.key.lock</c> (held only while creating), so two creators can never both publish a key.
/// </summary>
public sealed partial class FileScopeKeyStore : IScopeKeyStore
{
    private const int KeyLength = 32;
    private const int ReadAttempts = 3;
    private const int LockAttempts = 200;
    private static readonly TimeSpan s_firstRetryDelay = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan s_secondRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly string _root;
    private readonly Func<byte[], byte[]>? _protect;
    private readonly Func<byte[], byte[]>? _unprotect;
    private readonly Func<TimeSpan, CancellationToken, Task> _retryDelay;
    private readonly Func<CancellationToken, Task> _afterAbsentCheck;
    private readonly Func<CancellationToken, Task> _afterLockAcquired;
    private readonly Func<byte[], bool>? _isCurrentFormat;
    private readonly ConcurrentDictionary<string, byte> _rewrapChecked = new();

    /// <summary>Initializes a new <see cref="FileScopeKeyStore"/>.</summary>
    /// <param name="root">Scopes root directory; defaults to <see cref="ClientStoragePaths.ScopesDirectory"/>.</param>
    /// <param name="protect">Optional transform applied to the key before it is written.</param>
    /// <param name="unprotect">Optional inverse of <paramref name="protect"/> applied after reading.</param>
    /// <param name="retryDelay">Waits between read attempts; defaults to <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.</param>
    /// <param name="isCurrentFormat">Returns <see langword="false"/> for stored bytes that <see cref="RewrapAsync"/> should rewrite in the current format; <see langword="null"/> means every file is current.</param>
    public FileScopeKeyStore(string? root = null, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null, Func<TimeSpan, CancellationToken, Task>? retryDelay = null, Func<byte[], bool>? isCurrentFormat = null)
        : this(root, protect, unprotect, retryDelay, afterAbsentCheck: null, afterLockAcquired: null, isCurrentFormat)
    {
    }

    /// <summary>Test seam: <paramref name="afterAbsentCheck"/> runs once per round after the key was found absent, before creation starts.</summary>
    internal FileScopeKeyStore(string? root, Func<byte[], byte[]>? protect, Func<byte[], byte[]>? unprotect, Func<TimeSpan, CancellationToken, Task>? retryDelay, Func<CancellationToken, Task>? afterAbsentCheck, Func<CancellationToken, Task>? afterLockAcquired = null, Func<byte[], bool>? isCurrentFormat = null)
    {
        _isCurrentFormat = isCurrentFormat;
        this._afterLockAcquired = afterLockAcquired ?? (static _ => Task.CompletedTask);
        this._afterAbsentCheck = afterAbsentCheck ?? (static _ => Task.CompletedTask);
        this._retryDelay = retryDelay ?? Task.Delay;
        _root = root ?? ClientStoragePaths.ScopesDirectory;
        _protect = protect;
        _unprotect = unprotect;
    }

    /// <inheritdoc />
    public async Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
    {
        string path = this.KeyPath(scopeKey);

        // A lost creation race re-reads the winner's key; a handful of rounds is far more than ever needed.
        for (int round = 0; round < 4; round++)
        {
            byte[]? existing = await this.ReadExistingAsync(path, ct).ConfigureAwait(false);
            if (existing is not null)
            {
                await this.RewrapOnFirstUseAsync(scopeKey, ct).ConfigureAwait(false);
                return existing;
            }

            await this._afterAbsentCheck(ct).ConfigureAwait(false);
            byte[]? created = await this.TryCreateAsync(path, ct).ConfigureAwait(false);
            if (created is not null)
            {
                return created;
            }
        }

        throw new ScopeKeyUnavailableException("The database key file changed repeatedly while it was being created.", null, isPermanent: false);
    }

    /// <summary>
    /// Rewrites the key file of <paramref name="scopeKey"/> in the current format when it is in an older or weaker one. The key value never
    /// changes, so an existing database and media cache stay readable. A file that cannot be decoded is never touched (permanent failure),
    /// and the rewritten bytes are read back and compared before they replace the file, which is the only overwrite in this class.
    /// </summary>
    /// <param name="scopeKey">The scope whose key file to upgrade.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns><see langword="true"/> when the file was rewritten; <see langword="false"/> when it is absent, already current, or no format check was configured.</returns>
    /// <exception cref="ScopeKeyUnavailableException">The key file cannot be decoded or read; nothing was changed.</exception>
    public async Task<bool> RewrapAsync(string scopeKey, CancellationToken ct = default)
    {
        string path = this.KeyPath(scopeKey);
        if (_isCurrentFormat is null || !File.Exists(path))
        {
            return false;
        }

        FileStream creationLock = await this.AcquireCreationLockAsync(path + ".lock", ct).ConfigureAwait(false);
        await using (creationLock.ConfigureAwait(false))
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            byte[]? stored = null;
            byte[]? key = null;
            byte[]? wrapped = null;
            byte[]? readBack = null;
            byte[]? verified = null;
            try
            {
                try
                {
                    stored = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                    key = this._unprotect is null ? (byte[])stored.Clone() : this._unprotect(stored);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return false;
                }
                catch (Exception ex) when (ex is CryptographicException or ArgumentException or NotSupportedException)
                {
                    throw new ScopeKeyUnavailableException("The database key file cannot be decrypted; it was left untouched.", ex, isPermanent: true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and (IOException or UnauthorizedAccessException))
                {
                    throw new ScopeKeyUnavailableException("The database key file could not be read (" + ex.GetType().Name + "); it was left untouched.", ex, isPermanent: false);
                }

                if (key.Length != KeyLength)
                {
                    throw new ScopeKeyUnavailableException("The database key file has an unexpected length; it was left untouched.", null, isPermanent: true);
                }

                if (_isCurrentFormat(stored))
                {
                    return false;
                }

                wrapped = this._protect is null ? (byte[])key.Clone() : this._protect((byte[])key.Clone());
                FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                }

                FileStream stream = new(temp, options);
                await using (stream.ConfigureAwait(false))
                {
                    await stream.WriteAsync(wrapped, ct).ConfigureAwait(false);
#pragma warning disable CA1849 // FileStream.FlushAsync cannot request an fsync; only Flush(bool) can.
                    stream.Flush(flushToDisk: true);
#pragma warning restore CA1849
                }

                readBack = await File.ReadAllBytesAsync(temp, ct).ConfigureAwait(false);
                verified = this._unprotect is null ? (byte[])readBack.Clone() : this._unprotect(readBack);
                if (!CryptographicOperations.FixedTimeEquals(verified, key))
                {
                    throw new ScopeKeyUnavailableException("The rewrapped database key did not read back identically; the existing file was left untouched.", null, isPermanent: false);
                }

                File.Move(temp, path, overwrite: true);
                return true;
            }
            finally
            {
                foreach (byte[]? buffer in new[] { stored, key, wrapped, readBack, verified })
                {
                    if (buffer is not null)
                    {
                        CryptographicOperations.ZeroMemory(buffer);
                    }
                }

                TryDelete(temp);
            }
        }
    }

    /// <summary>Upgrades the format of an existing key once per scope and process. A failure is left for the next start; the key itself was already read.</summary>
    private async Task RewrapOnFirstUseAsync(string scopeKey, CancellationToken ct)
    {
        if (_isCurrentFormat is null || !_rewrapChecked.TryAdd(scopeKey, 0))
        {
            return;
        }

        try
        {
            _ = await this.RewrapAsync(scopeKey, ct).ConfigureAwait(false);
        }
        catch (ScopeKeyUnavailableException)
        {
            // The caller already holds a usable key; the upgrade is retried at the next process start.
        }
    }

    /// <summary>Returns the key, <see langword="null"/> when the file does not exist, or throws <see cref="ScopeKeyUnavailableException"/>. Never creates or modifies a file.</summary>
    private async Task<byte[]?> ReadExistingAsync(string path, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            byte[]? stored = null;
            try
            {
                stored = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                byte[] key = this._unprotect is null ? (byte[])stored.Clone() : this._unprotect(stored);
                if (key.Length == KeyLength)
                {
                    return key;
                }

                CryptographicOperations.ZeroMemory(key);
                throw new ScopeKeyUnavailableException("The database key file has an unexpected length; it was left untouched.", null, isPermanent: true);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException or NotSupportedException)
            {
                throw new ScopeKeyUnavailableException("The database key file cannot be decrypted; it was left untouched.", ex, isPermanent: true);
            }
            catch (Exception ex) when (ex is not ScopeKeyUnavailableException and not OperationCanceledException and (IOException or UnauthorizedAccessException))
            {
                if (attempt >= ReadAttempts)
                {
                    throw new ScopeKeyUnavailableException(
                        "The database key file could not be read (" + ex.GetType().Name + "); it was left untouched.",
                        ex,
                        isPermanent: false);
                }
            }
            finally
            {
                if (stored is not null)
                {
                    CryptographicOperations.ZeroMemory(stored);
                }
            }

            await this._retryDelay(attempt == 1 ? s_firstRetryDelay : s_secondRetryDelay, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Creates the key file if it still does not exist. Returns <see langword="null"/> when another writer created it first.</summary>
    private async Task<byte[]?> TryCreateAsync(string path, CancellationToken ct)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        byte[] fresh = RandomNumberGenerator.GetBytes(KeyLength);
        byte[]? toWrite = null;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // Protect first: a throwing protect hook must create neither the lock nor a temp file.
            toWrite = this._protect is null ? (byte[])fresh.Clone() : this._protect((byte[])fresh.Clone());

            FileStream creationLock = await this.AcquireCreationLockAsync(path + ".lock", ct).ConfigureAwait(false);
            await using (creationLock.ConfigureAwait(false))
            {
                await this._afterLockAcquired(ct).ConfigureAwait(false);

                // A peer that held the lock before us may have published the key already.
                byte[]? winner = await this.ReadExistingAsync(path, ct).ConfigureAwait(false);
                if (winner is not null)
                {
                    CryptographicOperations.ZeroMemory(fresh);
                    return winner;
                }

                FileStreamOptions options = new()
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                };
                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                }

                FileStream stream = new(temp, options);
                await using (stream.ConfigureAwait(false))
                {
                    await stream.WriteAsync(toWrite, ct).ConfigureAwait(false);
#pragma warning disable CA1849 // FileStream.FlushAsync cannot request an fsync; only Flush(bool) can.
                    stream.Flush(flushToDisk: true);
#pragma warning restore CA1849
                }

                try
                {
                    File.Move(temp, path, overwrite: false);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Defence in depth for a peer that does not use the lock: never replace its key.
                    CryptographicOperations.ZeroMemory(fresh);
                    return null;
                }

                return fresh;
            }
        }
        catch
        {
            CryptographicOperations.ZeroMemory(fresh);
            throw;
        }
        finally
        {
            if (toWrite is not null)
            {
                CryptographicOperations.ZeroMemory(toWrite);
            }

            TryDelete(temp);
        }
    }

    /// <summary>Opens the advisory creation lock exclusively (never deleted, released by the OS on process death), waiting while a peer holds it.</summary>
    private async Task<FileStream> AcquireCreationLockAsync(string lockPath, CancellationToken ct)
    {
        FileStreamOptions options = new()
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        for (int attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, options);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= LockAttempts)
                {
                    throw new ScopeKeyUnavailableException(
                        "The database key creation lock stayed busy (" + ex.GetType().Name + "); no key was created.",
                        ex,
                        isPermanent: false);
                }
            }

            await this._retryDelay(s_firstRetryDelay, ct).ConfigureAwait(false);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; the file name is unique so a leftover is never reused.
        }
    }

    /// <inheritdoc />
    public Task DeleteDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
    {
        string path = this.KeyPath(scopeKey);
        ct.ThrowIfCancellationRequested();
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    [GeneratedRegex("^[0-9a-f]{16}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScopeKeyPattern();

    private string KeyPath(string scopeKey)
    {
        if (scopeKey is null || !ScopeKeyPattern().IsMatch(scopeKey))
        {
            throw new ArgumentException("Scope key must be 16 lowercase hex characters.", nameof(scopeKey));
        }

        return Path.Combine(_root, scopeKey, "db.key");
    }
}
