// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Showcase.Fakes;

/// <summary>
/// Thread-safe in-memory <see cref="IKnownHostStore"/> for headless tests and preview sessions.
/// </summary>
public sealed class InMemoryKnownHostStore : IKnownHostStore
{
    private readonly ConcurrentDictionary<string, KnownHostRecord> _hosts = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public Task<KnownHostRecord?> GetAsync(string hostKey, CancellationToken ct = default)
    {
        _ = ct;
        if (string.IsNullOrWhiteSpace(hostKey))
        {
            return Task.FromResult<KnownHostRecord?>(null);
        }

        _ = _hosts.TryGetValue(hostKey.Trim(), out KnownHostRecord? record);
        return Task.FromResult(record);
    }

    /// <inheritdoc />
    public Task SaveAsync(KnownHostRecord record, CancellationToken ct = default)
    {
        _ = ct;
        ArgumentNullException.ThrowIfNull(record);
        _hosts[record.HostKey.Trim()] = record;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveAsync(string hostKey, CancellationToken ct = default)
    {
        _ = ct;
        if (!string.IsNullOrWhiteSpace(hostKey))
        {
            _ = _hosts.TryRemove(hostKey.Trim(), out _);
        }

        return Task.CompletedTask;
    }
}
