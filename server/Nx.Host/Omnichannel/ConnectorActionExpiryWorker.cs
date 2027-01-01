// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;
using Nx.Host.Internal;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Ends the friend commands and poll acts that a connector never answered, also with the connector stopped, so that what
/// their payloads hold (phone digits, the text of a poll) is kept no longer than they live.
/// </summary>
internal sealed class ConnectorActionExpiryWorker(
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    IChannelFriendRequestStore friends,
    IChannelPollActionStore pollActions,
    TimeProvider time,
    TimeSpan interval,
    ILogger logger)
{
    // Its own timer, because OrganizationLoop.RunAsync has a fixed interval.
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(interval, time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await this.RunPassAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    internal Task RunPassAsync(CancellationToken ct)
        => OrganizationLoop.PassAsync(listOrganizations, this.ExpireAsync, logger.ConnectorActionPassFailed, ct);

    // Each action on its own, so a failing one does not keep the other from ending.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One failing action must not block the other; the failure is logged.")]
    private async Task ExpireAsync(OrganizationId organization, CancellationToken ct)
    {
        // Same expiry as the lazy path in ChannelFriendRequestService.
        try
        {
            _ = await friends
                .ExpireStaleAsync(organization, null, time.GetUtcNow(), ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.ConnectorActionExpiryFailed(organization.Value, "friend_request", ex.GetType().Name);
        }

        try
        {
            DateTimeOffset now = time.GetUtcNow();
            _ = await pollActions
                .ExpireAsync(organization, null, now - ChannelPollActionPolicy.CommandLifetime - ChannelPollActionPolicy.ExpiryGrace, now, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.ConnectorActionExpiryFailed(organization.Value, "poll_action", ex.GetType().Name);
        }
    }
}
