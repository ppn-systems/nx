// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Application.Identity.Sessions;

namespace Nx.Host.Sessions;

/// <summary>
/// Runs <see cref="OpenSessionPass"/> every <see cref="OpenSessionPass.Interval"/>. The first pass waits one interval: a
/// started host holds no connection that has not just signed in.
/// </summary>
internal sealed class OpenSessionWorker(OpenSessionPass pass, TimeProvider time)
{
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(OpenSessionPass.Interval, time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await pass.RunOnceAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }
}
