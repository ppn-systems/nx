// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;

namespace Nx.Connector.Zalo.Outbound;

/// <summary>
/// Composition facade of the Zalo outbound path: wires the Zalo adapter into the shared
/// <see cref="OutboundDeliveryLoop"/> and delegates both entry points to it.
/// </summary>
internal sealed class ZaloOutboundSender
{
    private readonly OutboundDeliveryLoop _loop;

    public ZaloOutboundSender(
        IOutboundJobStore jobs,
        IMessageActionStore actions,
        IMessageStateStore states,
        IChannelAccountStore accounts,
        IMediaObjectStore media,
        IZaloSessionProvider sessions,
        IZaloSessionApi api,
        TimeProvider time,
        TimeSpan minInterval,
        ILogger logger,
        IMediaBlobStore? blobs = null,
        long maxMediaBytes = ZaloMediaOptions.DefaultMaxBytes,
        TimeSpan? callTimeout = null,
        Func<Guid, bool>? mayDeliver = null,
        Action<Guid>? proxyRefused = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        OutboundJobLedger ledger = new(jobs, time, logger);
        ZaloMessageSender sender = new(jobs, actions, states, accounts, media, sessions, api, ledger, time, minInterval, logger, blobs, maxMediaBytes, callTimeout, proxyRefused);
        _loop = new OutboundDeliveryLoop(jobs, sender, ledger, logger, mayDeliver);
    }

    /// <summary>Claims and delivers due jobs of one account.</summary>
    public Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
        => _loop.ProcessAccountAsync(organizationId, channelAccountId, ct);

    /// <summary>Waits until no delivery pass of the account is running.</summary>
    public Task WaitForPassAsync(Guid channelAccountId, CancellationToken ct) => _loop.WaitForPassAsync(channelAccountId, ct);

    /// <summary>
    /// Fails every pending job of an account that is logged out. Never reads a session and never calls Zalo.
    /// Only for accounts in <c>NeedsRelogin</c> or <c>Disabled</c>: another replica may own an active account.
    /// </summary>
    public Task FailPendingAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
        => _loop.FailPendingAsync(organizationId, channelAccountId, ct);

    /// <summary>The file name sent to Zalo; see <see cref="ZaloMessageSender.ProviderFileName"/>.</summary>
    internal static string ProviderFileName(string storedName, string sniffedContentType) => ZaloMessageSender.ProviderFileName(storedName, sniffedContentType);
}
