// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Periodic omnichannel routing sweep: drains queued (unassigned, waiting) conversations because an agent may have
/// come online or become available.
/// Skipped when there is no PostgreSQL store; cancellation-safe; realtime events are published by the service
/// after each committed change.
/// </summary>
internal sealed class OmnichannelRoutingWorker
{
    private readonly IOrganizationDirectory _organizations;
    private readonly IRoutingService _routing;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="OmnichannelRoutingWorker"/>.</summary>
    public OmnichannelRoutingWorker(
        IOrganizationDirectory organizations,
        IRoutingService routing,
        TimeProvider time,
        TimeSpan interval,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(organizations);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);

        _organizations = organizations;
        _routing = routing;
        _time = time;
        _interval = interval;
        _logger = logger;
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failing sweep must not stop the periodic loop.")]
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(_interval, _time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await this.SweepAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    _logger.RelayFailed(ex, "routing_sweep");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>Runs one drain pass for every organization.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "One organization failing must not block the others.")]
    public async Task SweepAsync(CancellationToken ct)
    {
        IReadOnlyList<OrganizationId> organizations = await _organizations.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < organizations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                _ = await _routing.DrainQueueAsync(organizations[i], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.RelayFailed(ex, "routing_organization_sweep");
            }
        }
    }
}
