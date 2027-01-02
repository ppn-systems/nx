// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Host.Configuration;

namespace Nx.Host.DataSubjects;

/// <summary>
/// Polls every organization for due data-subject requests and runs one per organization per tick through
/// <see cref="DataSubjectJobRunner"/>. A failing organization is logged by id and exception type only and never stops the loop.
/// </summary>
internal sealed class DataSubjectWorker(
    IOrganizationDirectory organizations,
    DataSubjectJobRunner runner,
    DataSubjectOptions options,
    TimeProvider time,
    ILogger logger)
{
    /// <summary>Runs ticks until <paramref name="ct"/> is cancelled.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing tick must not stop the periodic loop.")]
    public async Task RunAsync(CancellationToken ct)
    {
        DataSubjectJobRunner.CleanupOrphanedTempFiles();
        logger.WorkerStarted(options.PollInterval.TotalSeconds);
        try
        {
            using PeriodicTimer timer = new(options.PollInterval, time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await this.TickAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>Runs one tick over every organization.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One failing organization must not block the others.")]
    internal async Task TickAsync(CancellationToken ct)
    {
        IReadOnlyList<OrganizationId> ids;
        try
        {
            ids = await organizations.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.TickFailed(ex.GetType().Name);
            return;
        }

        foreach (OrganizationId id in ids)
        {
            try
            {
                _ = await runner.RunOnceAsync(id, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.OrganizationFailed(id.Value, ex.GetType().Name);
            }
        }
    }
}
