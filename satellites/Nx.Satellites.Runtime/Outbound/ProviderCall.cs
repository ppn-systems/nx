// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.Runtime.Hosting;

namespace Nx.Satellites.Runtime.Outbound;

/// <summary>Raised only when the provider call's own deadline fired before the drain ended.</summary>
public sealed class ProviderCallTimedOutException : Exception
{
}

/// <summary>Raised when the stop signal arrived before the provider call was made: nothing left this process.</summary>
public sealed class ProviderCallNotStartedException(CancellationToken stop) : OperationCanceledException(stop)
{
}

/// <summary>Bounds a provider call with a deadline; never hand the deadline token to a database call.</summary>
public static class ProviderCall
{
    /// <summary>
    /// Runs <paramref name="call"/> under <paramref name="timeout"/>. <paramref name="stop"/> is the stop signal of the process:
    /// it starts no call once it is set, and a call that is already running may finish for <see cref="ShutdownTiming.DrainTime"/>.
    /// Past that the call is cancelled and this throws <see cref="OperationCanceledException"/>: the outcome is unknown.
    /// </summary>
    public static async Task<T> RunAsync<T>(TimeSpan timeout, TimeProvider time, Func<CancellationToken, Task<T>> call, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(call);
        if (stop.IsCancellationRequested)
        {
            throw new ProviderCallNotStartedException(stop);
        }

        using CancellationTokenSource drain = new(Timeout.InfiniteTimeSpan, time);
        using CancellationTokenRegistration onStop = stop.Register(
            static state => ((CancellationTokenSource)state!).CancelAfter(ShutdownTiming.DrainTime), drain);
        using CancellationTokenSource deadline = new(timeout, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(drain.Token, deadline.Token);
        try
        {
            return await call(linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (drain.IsCancellationRequested)
        {
            // Whatever the library made of the cancellation, this is the stop path: the job stays as it is.
            throw new OperationCanceledException("The drain time ended during a provider call.", ex, stop);
        }
        catch (Exception) when (deadline.IsCancellationRequested)
        {
            throw new ProviderCallTimedOutException();
        }
    }
}
