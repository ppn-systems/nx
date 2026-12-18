// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// File-backed <see cref="IScopeKeyStore"/>: <c>scopes/&lt;scopeKey&gt;/db.key</c>, optionally wrapped by protect/unprotect hooks (DPAPI on Windows).
/// </summary>
public sealed partial class FileScopeKeyStore : IScopeKeyStore
{
    private const int KeyLength = 32;

    private readonly string _root;
    private readonly Func<byte[], byte[]>? _protect;
    private readonly Func<byte[], byte[]>? _unprotect;

    /// <summary>Initializes a new <see cref="FileScopeKeyStore"/>.</summary>
    /// <param name="root">Scopes root directory; defaults to <see cref="ClientStoragePaths.ScopesDirectory"/>.</param>
    /// <param name="protect">Optional transform applied to the key before it is written.</param>
    /// <param name="unprotect">Optional inverse of <paramref name="protect"/> applied after reading.</param>
    public FileScopeKeyStore(string? root = null, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null)
    {
        _root = root ?? ClientStoragePaths.ScopesDirectory;
        _protect = protect;
        _unprotect = unprotect;
    }

    /// <inheritdoc />
    public async Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
    {
        string path = this.KeyPath(scopeKey);
        if (File.Exists(path))
        {
            byte[] stored = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            try
            {
                byte[] key = this._unprotect is null ? (byte[])stored.Clone() : this._unprotect(stored);
                if (key.Length == KeyLength)
                {
                    return key;
                }

                CryptographicOperations.ZeroMemory(key);
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException)
            {
                // Unreadable key (e.g. different Windows user): fall through and create a new one;
                // the store then moves the unreadable database aside.
            }
            finally
            {
                CryptographicOperations.ZeroMemory(stored);
            }
        }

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
        byte[] toWrite = this._protect is null ? (byte[])fresh.Clone() : this._protect((byte[])fresh.Clone());
        try
        {
            string temp = path + ".tmp";
            FileStreamOptions options = new()
            {
                Mode = FileMode.Create,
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
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(toWrite);
        }

        return fresh;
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
