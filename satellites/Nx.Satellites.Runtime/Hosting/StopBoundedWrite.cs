// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Runtime.Hosting;

/// <summary>A database write of something already known, which the stop signal must not lose.</summary>
public static class StopBoundedWrite
{
    /// <summary>
    /// Runs <paramref name="write"/> with a token the stop does not cancel: once <paramref name="stop"/> is set the write has
    /// <see cref="ShutdownTiming.WriteLimit"/> left. Without a stop only the store's own command timeout bounds it.
    /// </summary>
    public static async Task RunAsync(Func<CancellationToken, Task> write, TimeProvider time, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(time);
        using CancellationTokenSource limit = new(Timeout.InfiniteTimeSpan, time);
        using CancellationTokenRegistration onStop = stop.Register(
            static state => ((CancellationTokenSource)state!).CancelAfter(ShutdownTiming.WriteLimit), limit);
        await write(limit.Token).ConfigureAwait(false);
    }
}
