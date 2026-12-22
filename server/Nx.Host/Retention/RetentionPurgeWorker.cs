// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Application.Retention;
using Nx.Host.Configuration;

namespace Nx.Host.Retention;

/// <summary>
/// Runs <see cref="RetentionPurgeService.PurgeAllAsync"/> on a <see cref="PeriodicTimer"/>. The first pass waits one full interval, so a purge never
/// runs during start-up migration. A failing pass is logged by exception type and the loop continues.
/// </summary>
internal sealed class RetentionPurgeWorker(RetentionPurgeService service, RetentionOptions options, TimeProvider time, ILogger logger)
{
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing pass must not stop the periodic loop.")]
    public async Task RunAsync(CancellationToken ct)
    {
        if (!options.Enabled)
        {
            logger.WorkerDisabled();
            return;
        }

        logger.WorkerStarted(options.Interval.TotalMinutes);
        try
        {
            using PeriodicTimer timer = new(options.Interval, time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await service.PurgeAllAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    logger.PassFailed(ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }
}
