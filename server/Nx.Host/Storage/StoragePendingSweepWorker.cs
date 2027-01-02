// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Application.Storage;

namespace Nx.Host.Storage;

/// <summary>Runs <see cref="StoragePendingObjectSweeper.SweepAsync"/> every <see cref="Interval"/>. The first pass waits one interval.</summary>
internal sealed class StoragePendingSweepWorker(StoragePendingObjectSweeper sweeper, TimeProvider time)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(Interval, time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await sweeper.SweepAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }
}
