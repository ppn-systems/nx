// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence;

namespace Nx.Satellites.Runtime.Hosting;

/// <summary>
/// The supervisor shell shared by connectors: LISTEN + periodic fallback sweep + bounded shutdown. Never two sweeps at
/// once: the catch-up of a (re)connect and the periodic one take turns.
/// </summary>
public sealed class ConnectorRunLoop
{
    private readonly IPostgresNotificationListener _listener;
    private readonly IReadOnlyList<string> _channels;
    private readonly Func<string, string, CancellationToken, Task> _onNotification;
    private readonly Func<CancellationToken, Task> _sweep;
    private readonly TimeSpan _sweepInterval;
    private readonly TimeProvider _time;
    private readonly Action<Exception> _onSweepFailure;
    private readonly Func<Task> _whenIdle;

    /// <summary>Creates the loop.</summary>
    public ConnectorRunLoop(
        IPostgresNotificationListener listener,
        IReadOnlyList<string> channels,
        Func<string, string, CancellationToken, Task> onNotification,
        Func<CancellationToken, Task> sweep,
        TimeSpan sweepInterval,
        TimeProvider time,
        Action<Exception> onSweepFailure,
        Func<Task> whenIdle)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(onNotification);
        ArgumentNullException.ThrowIfNull(sweep);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(onSweepFailure);
        ArgumentNullException.ThrowIfNull(whenIdle);
        _listener = listener;
        _channels = channels;
        _onNotification = onNotification;
        _sweep = sweep;
        _sweepInterval = sweepInterval;
        _time = time;
        _onSweepFailure = onSweepFailure;
        _whenIdle = whenIdle;
    }

    /// <summary>Observer for listener failures: reports the exception type name only.</summary>
    public static Action<Exception> ListenerErrorObserver(Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return ex => report(ex.GetType().Name);
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled, then waits up to <see cref="ShutdownTiming.RunBudget"/> for running work.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using SemaphoreSlim sweepGate = new(1, 1);
        async Task SweepAloneAsync(CancellationToken sweepToken)
        {
            await sweepGate.WaitAsync(sweepToken).ConfigureAwait(false);
            try
            {
                await _sweep(sweepToken).ConfigureAwait(false);
            }
            finally
            {
                _ = sweepGate.Release();
            }
        }

        Task listen = _listener.RunAsync(_channels, _onNotification, SweepAloneAsync, ct);
        Task periodic = PeriodicSweep.RunAsync(_sweepInterval, _time, SweepAloneAsync, _onSweepFailure, ct);
        try
        {
            await Task.WhenAll(listen, periodic).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
        finally
        {
            try
            {
                await _whenIdle().WaitAsync(ShutdownTiming.RunBudget, _time, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Bounded by the run budget; unfinished never-started jobs are recovered by the lease sweep.
            }
        }
    }
}
