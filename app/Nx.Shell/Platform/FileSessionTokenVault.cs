// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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
/// A missing, unreadable or corrupt file reads as an empty vault and never throws or logs.
/// </summary>
public sealed class FileSessionTokenVault : ISessionTokenVault
{
    private readonly string _path;
    private readonly Func<byte[], byte[]>? _protect;
    private readonly Func<byte[], byte[]>? _unprotect;
    private readonly Lock _gate = new();

    /// <summary>Initializes a new <see cref="FileSessionTokenVault"/>.</summary>
    /// <param name="filePath">Vault file; defaults to <see cref="ClientStoragePaths.SessionVaultFilePath"/>.</param>
    /// <param name="protect">Transforms the plaintext before it is written.</param>
    /// <param name="unprotect">Reverses <paramref name="protect"/> after the file is read.</param>
    public FileSessionTokenVault(string? filePath = null, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null)
    {
        _path = filePath ?? ClientStoragePaths.SessionVaultFilePath;
        _protect = protect;
        _unprotect = unprotect;
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultFile file = this.Load();
            return ValueTask.FromResult(file.Entries.Find(e => e.Key == key));
        }
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadMostRecentAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultEntry? best = null;
            foreach (SessionVaultEntry entry in this.Load().Entries)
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
            SessionVaultFile file = this.Load();
            _ = file.Entries.RemoveAll(e => e.Key == entry.Key);
            file.Entries.Add(entry);
            this.Save(file);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultFile file = this.Load();
            if (file.Entries.RemoveAll(e => e.Key == key) > 0)
            {
                this.Save(file);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultFile file = this.Load();
            if (file.DeviceId != Guid.Empty)
            {
                return ValueTask.FromResult(file.DeviceId);
            }

            SessionVaultFile created = file with { DeviceId = Guid.CreateVersion7() };
            this.Save(created);
            return ValueTask.FromResult(created.DeviceId);
        }
    }

    private SessionVaultFile Load()
    {
        byte[]? plain = null;
        try
        {
            if (!File.Exists(_path))
            {
                return Empty();
            }

            byte[] stored = File.ReadAllBytes(_path);
            plain = _unprotect is null ? stored : _unprotect(stored);
            SessionVaultFile? file = JsonSerializer.Deserialize(plain, SessionVaultJsonContext.Default.SessionVaultFile);
            return file is null ? Empty() : file with { Entries = file.Entries ?? [] };
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Empty();
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    private void Save(SessionVaultFile file)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(file, SessionVaultJsonContext.Default.SessionVaultFile);
        byte[]? toWrite = null;
        string temp = _path + ".tmp";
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

            using (FileStream stream = new(temp, options))
            {
                stream.Write(toWrite);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never leave the protected (on Unix: plaintext) temp file behind after a failed write.
            TryDelete(temp);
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
}
