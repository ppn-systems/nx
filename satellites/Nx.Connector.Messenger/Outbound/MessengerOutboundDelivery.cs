// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Configuration;
using Nx.Connector.Messenger.Graph;
using Nx.Domain.Identifiers;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;

namespace Nx.Connector.Messenger.Outbound;

/// <summary>
/// Composition facade of the Facebook Page outbound path: wires the Messenger adapter into the shared
/// <see cref="OutboundDeliveryLoop"/> and delegates both entry points to it.
/// </summary>
internal sealed class MessengerOutboundDelivery
{
    private readonly OutboundDeliveryLoop _loop;

    public MessengerOutboundDelivery(
        IOutboundJobStore jobs,
        IChannelAccountStore accounts,
        IMessengerGraphClient graph,
        MessengerConnectorOptions options,
        TimeProvider time,
        ILogger logger,
        SemaphoreSlim mediaGate,
        IPageTokenProtector? pageTokens = null,
        IMediaObjectStore? media = null,
        IMediaBlobStore? blobs = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        OutboundJobLedger ledger = new(jobs, time, logger);
        MessengerMessageSender sender = new(jobs, accounts, graph, options, new MessengerPageTokenResolver(accounts, pageTokens, logger), ledger, time, logger, mediaGate, media, blobs);
        _loop = new OutboundDeliveryLoop(jobs, sender, ledger, logger);
    }

    /// <summary>Claims and delivers due jobs of one account.</summary>
    public Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
        => _loop.ProcessAccountAsync(organizationId, channelAccountId, ct);

    /// <summary>
    /// Fails every pending job of an account that is logged out. Never reads a token and never calls Graph.
    /// Only for accounts in <c>NeedsRelogin</c> or <c>Disabled</c>.
    /// </summary>
    public Task FailPendingAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
        => _loop.FailPendingAsync(organizationId, channelAccountId, ct);
}
