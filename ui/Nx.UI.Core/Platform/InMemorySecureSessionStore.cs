// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Platform;

/// <summary>
/// Process-scoped in-memory <see cref="ISecureSessionStore"/> implementation used as default/test fallback.
/// </summary>
public sealed class InMemorySecureSessionStore : ISecureSessionStore
{
    private readonly ConcurrentDictionary<string, string> _tokens = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<string?> ReadTokenAsync(string scopeKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        _ = ct;
        _ = _tokens.TryGetValue(scopeKey, out string? token);
        return Task.FromResult(token);
    }

    /// <inheritdoc />
    public Task WriteTokenAsync(string scopeKey, string token, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        ArgumentNullException.ThrowIfNull(token);
        _ = ct;
        _tokens[scopeKey] = token;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteTokenAsync(string scopeKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        _ = ct;
        _ = _tokens.TryRemove(scopeKey, out _);
        return Task.CompletedTask;
    }
}
