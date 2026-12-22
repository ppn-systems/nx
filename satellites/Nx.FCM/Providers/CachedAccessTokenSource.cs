// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.FCM.Providers;

/// <summary>Caches a bearer token until five minutes before expiry; refreshes are single-flight.</summary>
internal abstract class CachedAccessTokenSource : IAccessTokenSource, IDisposable
{
    private static readonly TimeSpan s_refreshMargin = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private string? _token;
    private DateTimeOffset _refreshAt;

    protected CachedAccessTokenSource(TimeProvider timeProvider) => _timeProvider = timeProvider;

    public void Dispose() => _gate.Dispose();

    public async ValueTask<string> GetTokenAsync(CancellationToken ct)
    {
        string? cached = Volatile.Read(ref _token);
        if (cached is not null && _timeProvider.GetUtcNow() < _refreshAt)
        {
            return cached;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_token is not null && _timeProvider.GetUtcNow() < _refreshAt)
            {
                return _token;
            }

            (string token, TimeSpan lifetime) = await this.FetchAsync(ct).ConfigureAwait(false);
            _refreshAt = _timeProvider.GetUtcNow() + lifetime - s_refreshMargin;
            Volatile.Write(ref _token, token);
            return token;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    public void Invalidate() => Volatile.Write(ref _token, null);

    /// <summary>Requests a fresh token and its lifetime from the identity provider.</summary>
    protected abstract Task<(string Token, TimeSpan Lifetime)> FetchAsync(CancellationToken ct);
}
