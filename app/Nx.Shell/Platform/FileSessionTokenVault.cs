// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Client.Sessions;
using Nx.Client.Sessions.Abstractions;
using Nx.Shell.Serialization;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Platform;

/// <summary>
/// File-backed <see cref="ISessionTokenVault"/>: one file holds the installation's device id and every stored session.
/// The whole file passes through the optional <c>protect</c> transform (DPAPI on Windows); elsewhere it is an owner-only file.
/// A missing file reads as an empty vault. A file that exists but cannot be read throws <see cref="SessionVaultUnavailableException"/>
/// and is never overwritten; a corrupt file is restored from the previous-generation <c>.bak</c> or renamed to <c>.corrupt-&lt;ms&gt;</c>.
/// A decrypt failure of the primary file is retried a bounded number of times before the file is treated as corrupt.
/// Nothing is logged and no message contains file contents.
/// </summary>
public sealed class FileSessionTokenVault : ISessionTokenVault
{
    private const int ReadAttempts = 3;
    private const int MaxQuarantined = 3;
    private const int DecryptAttempts = 3;
    private static readonly TimeSpan s_firstRetryDelay = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan s_secondRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan s_firstDecryptRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_secondDecryptRetryDelay = TimeSpan.FromMilliseconds(250);

    private readonly string _path;
    private readonly Action<TimeSpan> _retryDelay;
    private readonly Func<byte[], byte[]>? _protect;
    private readonly Func<byte[], byte[]>? _unprotect;
    private readonly Lock _gate = new();

    /// <summary>Initializes a new <see cref="FileSessionTokenVault"/>.</summary>
    /// <param name="filePath">Vault file; defaults to <see cref="ClientStoragePaths.SessionVaultFilePath"/>.</param>
    /// <param name="protect">Transforms the plaintext before it is written.</param>
    /// <param name="unprotect">Reverses <paramref name="protect"/> after the file is read.</param>
    /// <param name="retryDelay">Waits between read attempts; defaults to <see cref="Thread.Sleep(TimeSpan)"/>.</param>
    public FileSessionTokenVault(string? filePath = null, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null, Action<TimeSpan>? retryDelay = null)
    {
        _retryDelay = retryDelay ?? Thread.Sleep;
        _path = filePath ?? ClientStoragePaths.SessionVaultFilePath;
        _protect = protect;
        _unprotect = unprotect;
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultFile file = this.Load().File;
            return ValueTask.FromResult(file.Entries.Find(e => e.Key == key));
        }
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadMostRecentAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultEntry? best = null;
            foreach (SessionVaultEntry entry in this.Load().File.Entries)
            {
                if (best is null || entry.LastUsedAtUnixMs > best.LastUsedAtUnixMs)
                {
                    best = entry;
                }
            }

            return ValueTask.FromResult(best);
        }
    }

    /// <inheritdoc />
    public ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            LoadedVault loaded = this.Load();
            SessionVaultFile file = loaded.File;
            _ = file.Entries.RemoveAll(e => e.Key == entry.Key);
            file.Entries.Add(entry);
            this.Save(file, loaded.PrimaryIsGood);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            LoadedVault loaded = this.Load();
            SessionVaultFile file = loaded.File;
            if (file.Entries.RemoveAll(e => e.Key == key) > 0)
            {
                this.Save(file, loaded.PrimaryIsGood);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            LoadedVault loaded = this.Load();
            SessionVaultFile file = loaded.File;
            if (file.DeviceId != Guid.Empty)
            {
                return ValueTask.FromResult(file.DeviceId);
            }

            SessionVaultFile created = file with { DeviceId = Guid.CreateVersion7() };
            this.Save(created, loaded.PrimaryIsGood);
            return ValueTask.FromResult(created.DeviceId);
        }
    }

    /// <summary>
    /// Loads the vault. A missing file is an empty vault; a file that cannot be read throws and is never replaced by a save.
    /// A permanently corrupt primary falls back to the previous generation, otherwise it is quarantined (renamed, never deleted).
    /// </summary>
    private LoadedVault Load()
    {
        ReadKind kind = this.TryLoadFile(_path, retryDecrypt: true, out SessionVaultFile? file);
        if (kind == ReadKind.Loaded)
        {
            return new LoadedVault(file!, PrimaryIsGood: true);
        }

        if (kind == ReadKind.Absent)
        {
            return new LoadedVault(Empty(), PrimaryIsGood: true);
        }

        // Permanent corruption of the primary: the previous generation is the only recovery path.
        if (this.TryLoadFile(this.BackupPath, retryDecrypt: false, out SessionVaultFile? backup) == ReadKind.Loaded)
        {
            return new LoadedVault(backup!, PrimaryIsGood: false);
        }

        this.Quarantine();
        return new LoadedVault(Empty(), PrimaryIsGood: true);
    }

    private ReadKind TryLoadFile(string path, bool retryDecrypt, out SessionVaultFile? file)
    {
        file = null;
        byte[]? stored = null;
        byte[]? plain = null;
        try
        {
            int decryptAttempt = 1;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    stored = File.ReadAllBytes(path);
                    plain = _unprotect is null ? stored : _unprotect(stored);
                    break;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return ReadKind.Absent;
                }
                catch (CryptographicException) when (retryDecrypt && decryptAttempt < DecryptAttempts)
                {
                    // Possibly a momentary DPAPI failure: re-read the file (it may have been replaced) before treating it as corrupt.
                    Discard(ref stored, ref plain);
                    _retryDelay(decryptAttempt == 1 ? s_firstDecryptRetryDelay : s_secondDecryptRetryDelay);
                    decryptAttempt++;
                    attempt--;
                }
                catch (Exception ex) when (ex is CryptographicException or ArgumentException or NotSupportedException)
                {
                    return ReadKind.Permanent;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= ReadAttempts)
                    {
                        throw new SessionVaultUnavailableException(
                            "The session vault could not be read (" + ex.GetType().Name + "); it was left untouched.",
                            ex,
                            isPermanent: false);
                    }

                    Discard(ref stored, ref plain);
                    _retryDelay(attempt == 1 ? s_firstRetryDelay : s_secondRetryDelay);
                }
            }

            SessionVaultFile? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize(plain, SessionVaultJsonContext.Default.SessionVaultFile);
            }
            catch (JsonException)
            {
                return ReadKind.Permanent;
            }

            if (parsed is null)
            {
                return ReadKind.Permanent;
            }

            file = parsed with { Entries = parsed.Entries ?? [] };
            return ReadKind.Loaded;
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }

            if (stored is not null && !ReferenceEquals(stored, plain))
            {
                CryptographicOperations.ZeroMemory(stored);
            }
        }
    }

    private static void Discard(ref byte[]? stored, ref byte[]? plain)
    {
        if (plain is not null)
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        if (stored is not null && !ReferenceEquals(stored, plain))
        {
            CryptographicOperations.ZeroMemory(stored);
        }

        stored = null;
        plain = null;
    }

    private void Quarantine()
    {
        try
        {
            string target = _path + ".corrupt-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            File.Move(_path, target, overwrite: false);
            this.PruneQuarantine();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SessionVaultUnavailableException(
                "The corrupt session vault could not be set aside; it was left untouched.",
                ex,
                isPermanent: false);
        }
    }

    private void PruneQuarantine()
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (directory is null)
        {
            return;
        }

        string prefix = Path.GetFileName(_path) + ".corrupt-";
        List<(long Stamp, string Path)> found = [];
        foreach (string candidate in Directory.GetFiles(directory, prefix + "*"))
        {
            string suffix = Path.GetFileName(candidate)[prefix.Length..];
            if (long.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out long stamp))
            {
                found.Add((stamp, candidate));
            }
        }

        found.Sort(static (x, y) => y.Stamp.CompareTo(x.Stamp));
        for (int i = MaxQuarantined; i < found.Count; i++)
        {
            TryDelete(found[i].Path);
        }
    }

    private void Save(SessionVaultFile file, bool backupPrimary)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(file, SessionVaultJsonContext.Default.SessionVaultFile);
        byte[]? toWrite = null;
        string temp = _path + ".tmp";
        string backupTemp = this.BackupPath + ".tmp";
        try
        {
            toWrite = _protect is null ? plain : _protect(plain);

            string? directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            if (backupPrimary && File.Exists(_path))
            {
                // Keep the previous generation (same protected form) so a corrupt primary can be recovered.
                byte[] previous = File.ReadAllBytes(_path);
                try
                {
                    WriteOwnerOnly(backupTemp, previous);
                    File.Move(backupTemp, this.BackupPath, overwrite: true);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(previous);
                }
            }

            WriteOwnerOnly(temp, toWrite);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never leave the protected (on Unix: plaintext) temp file behind after a failed write.
            TryDelete(temp);
            TryDelete(backupTemp);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            if (toWrite is not null && !ReferenceEquals(toWrite, plain))
            {
                CryptographicOperations.ZeroMemory(toWrite);
            }
        }
    }

    private static void WriteOwnerOnly(string temp, byte[] content)
    {
        // A stale temp keeps its old mode (UnixCreateMode applies only on creation), so never reuse one.
        File.Delete(temp);
        FileStreamOptions options = new()
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using FileStream stream = new(temp, options);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private string BackupPath => _path + ".bak";

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; the next write deletes a stale temp before creating it.
        }
    }

    private static SessionVaultFile Empty() => new(Guid.Empty, new List<SessionVaultEntry>());

    private enum ReadKind
    {
        Absent,
        Loaded,
        Permanent,
    }

    private readonly record struct LoadedVault(SessionVaultFile File, bool PrimaryIsGood);
}
