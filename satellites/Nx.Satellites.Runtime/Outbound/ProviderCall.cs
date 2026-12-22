// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.Runtime.Hosting;

namespace Nx.Satellites.Runtime.Outbound;

/// <summary>Raised only when the provider call's own deadline fired before a stop ended it.</summary>
public sealed class ProviderCallTimedOutException : Exception
{
}

/// <summary>Raised when the stop signal arrived before the provider call was made: nothing left this process.</summary>
public sealed class ProviderCallNotStartedException(CancellationToken stop) : OperationCanceledException(stop)
{
}

/// <summary>
/// The one way a connector calls its provider: every call ends within a finite limit, also when the library ignores its token.
/// A call that is given up on is observed and its late answer is dropped, so a delegate holds the provider call only and writes nothing.
/// The limit token is never handed to a database call.
/// </summary>
public static class ProviderCall
{
    /// <summary>
    /// Runs a call that may take effect at the provider under <paramref name="timeout"/>. <paramref name="stop"/> is the stop signal of the
    /// process: it starts no call once it is set, and a call that is already running may finish for <see cref="ShutdownTiming.DrainTime"/>.
    /// Past that this throws <see cref="OperationCanceledException"/>; past <paramref name="timeout"/> it throws
    /// <see cref="ProviderCallTimedOutException"/>. In both cases the outcome is unknown.
    /// </summary>
    public static async Task<T> RunAsync<T>(TimeSpan timeout, TimeProvider time, Func<CancellationToken, Task<T>> call, CancellationToken stop)
    {
        Require(timeout, time, call, stop);

        using CancellationTokenSource drain = new(Timeout.InfiniteTimeSpan, time);
        using CancellationTokenRegistration onStop = stop.Register(
            static state => ((CancellationTokenSource)state!).CancelAfter(ShutdownTiming.DrainTime), drain);
        return await BoundedAsync(timeout, time, call, drain.Token, stop).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs a call that only reads, or whose answer is worthless after a stop, under <paramref name="timeout"/>: the stop ends it at
    /// once with <see cref="OperationCanceledException"/>, and past the limit this throws <see cref="ProviderCallTimedOutException"/>.
    /// </summary>
    public static async Task<T> ReadAsync<T>(TimeSpan timeout, TimeProvider time, Func<CancellationToken, Task<T>> call, CancellationToken stop)
    {
        Require(timeout, time, call, stop);
        return await BoundedAsync(timeout, time, call, stop, stop).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs a call that lives until it is stopped (a listener). It has no deadline while <paramref name="stop"/> is not set; after the
    /// stop it has <paramref name="stopLimit"/> to end, and then this throws <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task RunUntilStoppedAsync(TimeSpan stopLimit, TimeProvider time, Func<CancellationToken, Task> call, CancellationToken stop)
    {
        Require(stopLimit, time, call, stop);

        using CancellationTokenSource abandon = new(Timeout.InfiniteTimeSpan, time);
        using CancellationTokenRegistration onStop = stop.Register(
            () => abandon.CancelAfter(stopLimit));
        Task running = call(stop);
        Observe(running);
        try
        {
            await running.WaitAsync(abandon.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (abandon.IsCancellationRequested)
        {
            throw new OperationCanceledException("A provider call did not end after its stop.", ex, stop);
        }
    }

    private static void Require(TimeSpan limit, TimeProvider time, Delegate call, CancellationToken stop)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limit, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(call);
        if (stop.IsCancellationRequested)
        {
            throw new ProviderCallNotStartedException(stop);
        }
    }

    // ended is what a stop cancels: the drain of a call that may take effect, the stop itself for a read.
    private static async Task<T> BoundedAsync<T>(
        TimeSpan timeout,
        TimeProvider time,
        Func<CancellationToken, Task<T>> call,
        CancellationToken ended,
        CancellationToken stop)
    {
        using CancellationTokenSource deadline = new(timeout, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ended, deadline.Token);
        try
        {
            Task<T> running = call(linked.Token);
            Observe(running);
            return await running.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ended.IsCancellationRequested)
        {
            // Whatever the library made of the cancellation, this is the stop path: the job stays as it is.
            throw new OperationCanceledException("A stop ended a provider call.", ex, stop);
        }
        catch (Exception) when (deadline.IsCancellationRequested)
        {
            throw new ProviderCallTimedOutException();
        }
    }

    // A call that is given up on may still fail later; reading the exception keeps it from surfacing as unobserved.
    private static void Observe(Task running)
        => _ = running.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
}
