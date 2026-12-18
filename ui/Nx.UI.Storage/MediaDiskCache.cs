// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage;

/// <summary>
/// Per-scope on-disk cache of immutable object bytes stored at <c>media/&lt;scope&gt;/&lt;objectId:N&gt;</c>.
/// Keyed strictly by object id (never by presigned URL). Never evicts files.
/// </summary>
public sealed class MediaDiskCache
{
    private readonly string _directory;

    /// <summary>Initializes a cache for <paramref name="scopeKey"/> (16 lowercase hex chars) under <paramref name="rootDirectory"/>.</summary>
    public MediaDiskCache(string scopeKey, string? rootDirectory = null)
    {
        if (!IsValidScopeKey(scopeKey))
        {
            throw new ArgumentException("Scope key must be 16 lowercase hex characters.", nameof(scopeKey));
        }

        _directory = Path.Combine(rootDirectory ?? ClientStoragePaths.MediaDirectory, scopeKey);
    }

    /// <summary>Returns the cache file path for <paramref name="objectId"/>.</summary>
    public string GetPath(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            throw new ArgumentException("Object id must not be empty.", nameof(objectId));
        }

        return Path.Combine(_directory, objectId.ToString("N"));
    }

    /// <summary>True when a non-empty cached file exists for <paramref name="objectId"/>. No network.</summary>
    public bool Contains(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            return false;
        }

        FileInfo info = new(this.GetPath(objectId));
        return info.Exists && info.Length > 0;
    }

    /// <summary>Reads cached bytes, or <c>null</c> when absent or empty.</summary>
    public async Task<byte[]?> TryReadAsync(Guid objectId, CancellationToken ct = default)
    {
        if (!this.Contains(objectId))
        {
            return null;
        }

        try
        {
            byte[] data = await File.ReadAllBytesAsync(this.GetPath(objectId), ct).ConfigureAwait(false);
            return data.Length == 0 ? null : data;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Atomically writes <paramref name="data"/> (temp file then move).</summary>
    public async Task WriteAsync(Guid objectId, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        string path = this.GetPath(objectId);

        DirectoryInfo dir = Directory.CreateDirectory(_directory);
        if (!OperatingSystem.IsWindows())
        {
            dir.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        }

        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp, data, ct).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(tmp);
            }
            catch (IOException)
            {
                // best effort cleanup
            }

            throw;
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
