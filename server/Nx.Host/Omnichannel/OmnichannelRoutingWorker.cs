// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Periodic omnichannel routing sweep: drains queued (unassigned, waiting) conversations because an agent may have
/// come online or become available.
/// Skipped when there is no PostgreSQL store; cancellation-safe; realtime events are published by the service
/// after each committed change.
/// </summary>
internal sealed class OmnichannelRoutingWorker
{
    private readonly IChannelRegistryStore _registry;
    private readonly IRoutingService _routing;
    private readonly IChannelFriendRequestStore _friends;
    private readonly IChannelPollActionStore _pollActions;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="OmnichannelRoutingWorker"/>.</summary>
    public OmnichannelRoutingWorker(
        IChannelRegistryStore registry,
        IRoutingService routing,
        TimeProvider time,
        TimeSpan interval,
        ILogger logger,
        IChannelFriendRequestStore friends,
        IChannelPollActionStore pollActions)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(pollActions);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);

        _registry = registry;
        _routing = routing;
        _time = time;
        _interval = interval;
        _logger = logger;
        _friends = friends;
        _pollActions = pollActions;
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
        IReadOnlyList<OrganizationId> organizations = await _registry.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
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

            // Best effort: bounds how long an unanswered friend command (and the phone digits in its payload) is kept even when
            // nobody polls again and the connector is offline. Same expiry as the lazy path in ChannelFriendRequestService.
            try
            {
                _ = await _friends
                    .ExpireStaleAsync(organizations[i], null, _time.GetUtcNow(), ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.InboundOrganizationFailed(organizations[i].Value, ex.GetType().Name);
            }

            // A poll act with no answer is ended, also with the connector stopped; what a create held is overwritten with it.
            try
            {
                DateTimeOffset now = _time.GetUtcNow();
                _ = await _pollActions
                    .ExpireAsync(organizations[i], null, now - ChannelPollActionPolicy.CommandLifetime - ChannelPollActionPolicy.ExpiryGrace, now, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.InboundOrganizationFailed(organizations[i].Value, ex.GetType().Name);
            }
        }
    }
}
