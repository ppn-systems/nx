// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage.Privacy;

/// <summary>Native AOT-safe per-scope JSON file store for <see cref="PrivacyAckRecord"/>.</summary>
public sealed class JsonFilePrivacyAckStore : IPrivacyAckStore
{
    private static readonly PrivacyAckRecord s_empty = new(0, 0);

    private static readonly SemaphoreSlim s_saveGate = new(1, 1);
    private readonly string? _rootDirectory;
    private readonly ConcurrentDictionary<string, AtomicJsonFileStore<PrivacyAckRecord>> _stores = new(StringComparer.Ordinal);

    /// <summary>Initializes a new <see cref="JsonFilePrivacyAckStore"/>.</summary>
    /// <param name="rootDirectory">Optional scopes root directory (tests); defaults to <see cref="ClientStoragePaths.ScopesDirectory"/>.</param>
    public JsonFilePrivacyAckStore(string? rootDirectory = null)
        => _rootDirectory = string.IsNullOrWhiteSpace(rootDirectory) ? null : rootDirectory;

    /// <inheritdoc />
    public async Task<PrivacyAckRecord?> GetAsync(string scopeKey, CancellationToken ct = default)
    {
        PrivacyAckRecord record = await this.StoreFor(scopeKey).LoadAsync(ct).ConfigureAwait(false);
        return record.Version > 0 ? record : null;
    }

    /// <inheritdoc />
    public async Task SaveAsync(string scopeKey, PrivacyAckRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        AtomicJsonFileStore<PrivacyAckRecord> store = this.StoreFor(scopeKey);
        await s_saveGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            PrivacyAckRecord current = await store.LoadAsync(ct).ConfigureAwait(false);
            if (record.Version > current.Version)
            {
                await store.SaveAsync(record, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = s_saveGate.Release();
        }
    }

    private AtomicJsonFileStore<PrivacyAckRecord> StoreFor(string scopeKey)
    {
        string path = ClientStoragePaths.GetPrivacyAckPath(scopeKey);
        if (_rootDirectory is not null)
        {
            path = Path.Combine(_rootDirectory, scopeKey, "privacy_ack.json");
        }

        return _stores.GetOrAdd(
            path,
            static p => new AtomicJsonFileStore<PrivacyAckRecord>(p, PrivacyAckJsonContext.Default.PrivacyAckRecord, static () => s_empty));
    }
}
