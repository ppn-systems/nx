// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Identity;
using Nx.Domain.Identifiers;

namespace Nx.Host.Announcements;

/// <summary>
/// Starts and ends planned announcements: every <see cref="Interval"/>, and once at start-up so that whatever came due
/// while the Host was down is handled at once. What was handled is recorded in the database, so nothing happens twice.
/// </summary>
internal sealed class AnnouncementWorker(
    IAnnouncementService service,
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    TimeProvider time,
    ILogger logger)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(Interval, time);
            do
            {
                await this.RunPassAsync(ct).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>One pass over every organization; one failing organization never stops the others.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing pass must not stop the periodic loop or the other organizations.")]
    internal async Task RunPassAsync(CancellationToken ct)
    {
        try
        {
            foreach (OrganizationId organization in await listOrganizations(ct).ConfigureAwait(false))
            {
                try
                {
                    await service.ProcessDueAsync(organization, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    logger.AnnouncementPassFailed(organization.Value, ex.GetType().Name);
                }
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.AnnouncementPassFailed(Guid.Empty, ex.GetType().Name);
        }
    }
}
