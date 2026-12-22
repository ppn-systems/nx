// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Holds one dedicated PostgreSQL connection and takes session-level advisory locks on it, so that one named
/// resource (for example a Zalo uid) has exactly one owner across all replicas. If the connection drops,
/// PostgreSQL releases every lock and <see cref="ConnectionLost"/> is raised once.
/// </summary>
public sealed class PostgresAdvisoryLockSession : IAsyncDisposable
{
    // No table access: these statements only take or release a process-wide advisory lock, so they carry no organization_id.
    private const string TryLockStatement = "SELECT pg_try_advisory_lock(hashtextextended($1, 0));";
    private const string UnlockStatement = "SELECT pg_advisory_unlock(hashtextextended($1, 0));";

    private readonly NpgsqlDataSource _dataSource;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private NpgsqlConnection? _connection;

    /// <summary>Initializes a lock session that opens its dedicated connection from <paramref name="dataSource"/>.</summary>
    public PostgresAdvisoryLockSession(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <summary>Raised once when the dedicated connection is found broken; every lock taken on it is gone.</summary>
    public event Action? ConnectionLost;

    /// <summary>Tries to take the advisory lock for <paramref name="key"/>; returns <see langword="false"/> when another session owns it.</summary>
    public async Task<bool> TryAcquireAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            NpgsqlConnection connection = await this.EnsureConnectionAsync(ct).ConfigureAwait(false);
            using NpgsqlCommand cmd = new(TryLockStatement, connection);
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = key });
            return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or System.IO.IOException)
        {
            await this.DropConnectionAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Releases the advisory lock for <paramref name="key"/> if this session holds it.</summary>
    public async Task ReleaseAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_connection is not { State: System.Data.ConnectionState.Open } connection)
            {
                return;
            }

            using NpgsqlCommand cmd = new(UnlockStatement, connection);
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = key });
            _ = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or System.IO.IOException)
        {
            await this.DropConnectionAsync().ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Probes the dedicated connection; raises <see cref="ConnectionLost"/> and returns <see langword="false"/> when it is broken.</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_connection is null)
            {
                return true;
            }

            using NpgsqlCommand cmd = new("SELECT 1;", _connection);
            _ = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or System.IO.IOException)
        {
            await this.DropConnectionAsync().ConfigureAwait(false);
            return false;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            NpgsqlConnection? connection = _connection;
            _connection = null;
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _ = _gate.Release();
            _gate.Dispose();
        }
    }

    private async Task<NpgsqlConnection> EnsureConnectionAsync(CancellationToken ct)
    {
        if (_connection is { State: System.Data.ConnectionState.Open } open)
        {
            return open;
        }

        if (_connection is not null)
        {
            await this.DropConnectionAsync().ConfigureAwait(false);
        }

        _connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        return _connection;
    }

    private async Task DropConnectionAsync()
    {
        NpgsqlConnection? connection = _connection;
        _connection = null;
        if (connection is null)
        {
            return;
        }

        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or System.IO.IOException)
        {
            // The connection is already broken; nothing left to release.
        }

        this.ConnectionLost?.Invoke();
    }
}
