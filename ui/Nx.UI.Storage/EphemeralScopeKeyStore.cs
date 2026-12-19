// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Storage;

/// <summary>In-memory key store: files written with it are unreadable after process exit (never plaintext).</summary>
internal sealed class EphemeralScopeKeyStore : IScopeKeyStore
{
    private readonly ConcurrentDictionary<string, byte[]> _keys = new(System.StringComparer.Ordinal);

    public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
    {
        byte[] key = this._keys.GetOrAdd(scopeKey, static _ => RandomNumberGenerator.GetBytes(32));
        return Task.FromResult((byte[])key.Clone());
    }

    public Task DeleteDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
    {
        if (this._keys.TryRemove(scopeKey, out byte[]? key))
        {
            CryptographicOperations.ZeroMemory(key);
        }

        return Task.CompletedTask;
    }
}
