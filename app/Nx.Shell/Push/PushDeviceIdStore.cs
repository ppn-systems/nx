// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Push;

/// <summary>Persists the server-issued push device id per scope (server + organization + member).</summary>
public interface IPushDeviceIdStore
{
    /// <summary>Loads the stored device id for <paramref name="scopeKey"/>, or <see langword="null"/>.</summary>
    Task<Guid?> LoadAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>Stores (or, with <see langword="null"/>, clears) the device id for <paramref name="scopeKey"/>.</summary>
    Task SaveAsync(string scopeKey, Guid? deviceId, CancellationToken ct = default);
}

/// <summary>Process-local <see cref="IPushDeviceIdStore"/> used by tests and showcase mode.</summary>
public sealed class InMemoryPushDeviceIdStore : IPushDeviceIdStore
{
    private readonly ConcurrentDictionary<string, Guid> _ids = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<Guid?> LoadAsync(string scopeKey, CancellationToken ct = default)
        => Task.FromResult<Guid?>(_ids.TryGetValue(scopeKey, out Guid id) ? id : null);

    /// <inheritdoc />
    public Task SaveAsync(string scopeKey, Guid? deviceId, CancellationToken ct = default)
    {
        if (deviceId is Guid id)
        {
            _ids[scopeKey] = id;
        }
        else
        {
            _ = _ids.TryRemove(scopeKey, out _);
        }

        return Task.CompletedTask;
    }
}

/// <summary>File-backed <see cref="IPushDeviceIdStore"/> (<c>scopes/&lt;scopeKey&gt;/push-device.id</c>); never holds a token.</summary>
public sealed class FilePushDeviceIdStore : IPushDeviceIdStore
{
    private readonly string _scopesDirectory;

    /// <summary>Initializes a new <see cref="FilePushDeviceIdStore"/>.</summary>
    public FilePushDeviceIdStore(string? scopesDirectory = null)
        => _scopesDirectory = string.IsNullOrWhiteSpace(scopesDirectory) ? ClientStoragePaths.ScopesDirectory : scopesDirectory;

    /// <inheritdoc />
    public async Task<Guid?> LoadAsync(string scopeKey, CancellationToken ct = default)
    {
        string path = this.PathFor(scopeKey);
        if (!File.Exists(path))
        {
            return null;
        }

        string text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        return Guid.TryParse(text.Trim(), out Guid id) ? id : null;
    }

    /// <inheritdoc />
    public async Task SaveAsync(string scopeKey, Guid? deviceId, CancellationToken ct = default)
    {
        string path = this.PathFor(scopeKey);
        if (deviceId is Guid id)
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, id.ToString("D"), ct).ConfigureAwait(false);
        }
        else if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathFor(string scopeKey)
    {
        // Same validation as the workspace database path: blocks path traversal.
        string workspace = ClientStoragePaths.GetWorkspaceDatabasePath(scopeKey);
        return Path.Combine(_scopesDirectory, Path.GetFileName(Path.GetDirectoryName(workspace))!, "push-device.id");
    }
}
