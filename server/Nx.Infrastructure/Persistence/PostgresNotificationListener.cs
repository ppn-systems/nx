// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Resilient PostgreSQL <c>LISTEN</c> helper. Holds one dedicated, non-pooled connection with keepalive,
/// reconnects with 1/2/5/15/60 s backoff, and runs the catch-up callback after every successful (re)connect.
/// Payloads are handed to the callback only; this class never logs them.
/// </summary>
public sealed class PostgresNotificationListener : IPostgresNotificationListener
{
    private const int KeepAliveSeconds = 30;

    private static readonly TimeSpan[] s_backoff =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(60),
    ];

    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;
    private readonly Action<Exception>? _errorObserver;

    /// <summary>Initializes a listener that opens its dedicated connection from <paramref name="connectionString"/>.</summary>
    /// <param name="connectionString">PostgreSQL connection string.</param>
    /// <param name="timeProvider">Clock used for reconnect delays; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="errorObserver">Optional observer for connection and callback failures (never receives payloads).</param>
    public PostgresNotificationListener(
        string connectionString,
        TimeProvider? timeProvider = null,
        Action<Exception>? errorObserver = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        NpgsqlConnectionStringBuilder csb = new(connectionString)
        {
            KeepAlive = KeepAliveSeconds,
            Pooling = false,
        };

        NpgsqlSlimDataSourceBuilder builder = new(csb.ConnectionString);
        _ = builder.EnableTransportSecurity();
        _dataSource = builder.Build();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _errorObserver = errorObserver;
    }

    /// <inheritdoc />
    public async Task RunAsync(
        IReadOnlyList<string> channels,
        Func<string, string, CancellationToken, Task> onNotification,
        Func<CancellationToken, Task> onConnected,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(onNotification);
        ArgumentNullException.ThrowIfNull(onConnected);

        if (channels.Count == 0)
        {
            throw new ArgumentException("At least one channel is required.", nameof(channels));
        }

        for (int i = 0; i < channels.Count; i++)
        {
            if (!IsValidChannelName(channels[i]))
            {
                throw new ArgumentException("Channel names must match ^[a-z_][a-z0-9_]{0,62}$.", nameof(channels));
            }
        }

        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await this.ListenOnceAsync(channels, onNotification, onConnected, () => failures = 0, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _errorObserver?.Invoke(ex);
            }

            TimeSpan delay = s_backoff[Math.Min(failures, s_backoff.Length - 1)];
            failures++;
            try
            {
                await Task.Delay(delay, _timeProvider, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
        }
    }

    internal static bool IsValidChannelName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 63)
        {
            return false;
        }

        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            bool letterOrUnderscore = c is (>= 'a' and <= 'z') or '_';
            bool digit = c is >= '0' and <= '9';
            if (!(letterOrUnderscore || (digit && i > 0)))
            {
                return false;
            }
        }

        return true;
    }

    private async Task ListenOnceAsync(
        IReadOnlyList<string> channels,
        Func<string, string, CancellationToken, Task> onNotification,
        Func<CancellationToken, Task> onConnected,
        Action onListening,
        CancellationToken ct)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            // Notification events are raised synchronously on this thread while WaitAsync runs.
            Queue<(string Channel, string Payload)> pending = new();
            connection.Notification += (_, e) => pending.Enqueue((e.Channel, e.Payload));

            for (int i = 0; i < channels.Count; i++)
            {
                using NpgsqlCommand listen = new($"LISTEN \"{channels[i]}\";", connection);
                _ = await listen.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            onListening();

            // PostgreSQL drops NOTIFY for disconnected listeners: always catch up after (re)connect.
            try
            {
                await onConnected(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                _errorObserver?.Invoke(ex);
            }

            while (true)
            {
                await this.DrainAsync(pending, onNotification, ct).ConfigureAwait(false);
                await connection.WaitAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private async Task DrainAsync(
        Queue<(string Channel, string Payload)> pending,
        Func<string, string, CancellationToken, Task> onNotification,
        CancellationToken ct)
    {
        while (pending.TryDequeue(out (string Channel, string Payload) item))
        {
            try
            {
                await onNotification(item.Channel, item.Payload, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                _errorObserver?.Invoke(ex);
            }
        }
    }
}
