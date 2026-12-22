// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Runtime;

/// <summary>The periodic fallback sweep loop shared by the connector supervisors.</summary>
public static class PeriodicSweep
{
    /// <summary>
    /// Runs <paramref name="sweep"/> every <paramref name="interval"/> until <paramref name="ct"/> is cancelled (which throws).
    /// A failing sweep is reported to <paramref name="onFailure"/> and the loop continues.
    /// </summary>
    public static async Task RunAsync(TimeSpan interval, TimeProvider time, Func<CancellationToken, Task> sweep, Action<Exception> onFailure, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(sweep);
        ArgumentNullException.ThrowIfNull(onFailure);
        using PeriodicTimer timer = new(interval, time);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            try
            {
                await sweep(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                onFailure(ex);
            }
        }
    }
}
