// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Grants at most one listener per Zalo uid across all replicas.</summary>
internal interface IZaloLeaseManager
{
    /// <summary>Raised when the lease connection drops; every lease is gone and runtimes must stop.</summary>
    event Action? Lost;

    Task<bool> TryAcquireAsync(string zaloUid, CancellationToken ct);

    Task ReleaseAsync(string zaloUid, CancellationToken ct);

    /// <summary>Probes the lease connection (raises <see cref="Lost"/> when it is broken).</summary>
    Task PingAsync(CancellationToken ct);
}

/// <summary>PostgreSQL advisory-lock leases keyed by Zalo uid (not account id) on one dedicated connection.</summary>
internal sealed class ZaloLeaseManager : IZaloLeaseManager, IAsyncDisposable
{
    private readonly PostgresAdvisoryLockSession _session;

    public ZaloLeaseManager(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _session = new PostgresAdvisoryLockSession(dataSource);
        _session.ConnectionLost += this.OnConnectionLost;
    }

    public event Action? Lost;

    public Task<bool> TryAcquireAsync(string zaloUid, CancellationToken ct)
        => _session.TryAcquireAsync(Key(zaloUid), ct);

    public Task ReleaseAsync(string zaloUid, CancellationToken ct)
        => _session.ReleaseAsync(Key(zaloUid), ct);

    public async Task PingAsync(CancellationToken ct)
        => _ = await _session.PingAsync(ct).ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        _session.ConnectionLost -= this.OnConnectionLost;
        await _session.DisposeAsync().ConfigureAwait(false);
    }

    private static string Key(string zaloUid) => "nx_zalo_uid:" + zaloUid;

    private void OnConnectionLost() => this.Lost?.Invoke();
}
