// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Satellites.Runtime.Internal;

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
    private readonly ILogger _logger;
    private readonly Func<Task> _whenIdle;

    /// <summary>Creates the loop.</summary>
    public ConnectorRunLoop(
        IPostgresNotificationListener listener,
        IReadOnlyList<string> channels,
        Func<string, string, CancellationToken, Task> onNotification,
        Func<CancellationToken, Task> sweep,
        TimeSpan sweepInterval,
        TimeProvider time,
        ILogger logger,
        Func<Task> whenIdle)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(onNotification);
        ArgumentNullException.ThrowIfNull(sweep);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(whenIdle);
        _listener = listener;
        _channels = channels;
        _onNotification = onNotification;
        _sweep = sweep;
        _sweepInterval = sweepInterval;
        _time = time;
        _logger = logger;
        _whenIdle = whenIdle;
    }

    /// <summary>Observer for the notification listener's failures: logs the exception type name only.</summary>
    public static Action<Exception> ListenerErrorObserver(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        return ex => logger.ListenerFailed(ex.GetType().Name);
    }

    /// <summary>Logs that one step of a connector's sweep failed while the rest goes on: the exception type name only.</summary>
    /// <param name="logger">The connector's logger.</param>
    /// <param name="step">A fixed word naming the step.</param>
    /// <param name="failure">What the step threw.</param>
    public static void SweepStepFailed(ILogger logger, string step, Exception failure)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(failure);
        logger.SweepItemFailed(step, failure.GetType().Name);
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

        Task listen = this.ListenAsync(SweepAloneAsync, ct);
        Task periodic = PeriodicSweep.RunAsync(_sweepInterval, _time, SweepAloneAsync, ex => _logger.SweepFailed(ErrorDescription.Of(ex)), ct);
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

    // The sweep goes on without the listener, so a listener that is gone is told here and not at the stop.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The error is logged here and the periodic sweep goes on.")]
    private async Task ListenAsync(Func<CancellationToken, Task> catchUp, CancellationToken ct)
    {
        try
        {
            await _listener.RunAsync(_channels, _onNotification, catchUp, ct).ConfigureAwait(false);
            if (!ct.IsCancellationRequested)
            {
                _logger.ListenerEnded("none");
            }
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            _logger.ListenerEnded(ErrorDescription.Of(ex));

            // The only error PostgresNotificationListener lets out. It is told here like any other and still fails the run.
            if (ex is OutOfMemoryException)
            {
                throw;
            }
        }
    }
}
