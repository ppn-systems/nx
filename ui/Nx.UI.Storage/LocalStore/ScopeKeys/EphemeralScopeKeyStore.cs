// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Storage.LocalStore.ScopeKeys;

/// <summary>In-memory key store: files written with it are unreadable after process exit (never plaintext).</summary>
internal sealed class EphemeralScopeKeyStore : IScopeKeyStore
{
    private readonly ConcurrentDictionary<string, byte[]> _keys = new(System.StringComparer.Ordinal);

    public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
    {
        byte[] key = _keys.GetOrAdd(scopeKey, static _ => RandomNumberGenerator.GetBytes(32));
        return Task.FromResult((byte[])key.Clone());
    }
}
