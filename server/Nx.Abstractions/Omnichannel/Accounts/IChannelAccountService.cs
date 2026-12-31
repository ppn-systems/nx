// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>Channel account management: QR login and connect, disconnect and reconnect commands. Every operation re-checks permissions server-side.</summary>
public interface IChannelAccountService
{
    /// <summary>
    /// Starts a QR login on <paramref name="kind"/> for the caller's organization. <paramref name="proxyId"/> is the egress
    /// proxy of a new account, or <see cref="Guid.Empty"/>; an existing account uses its own and refuses another.
    /// </summary>
    Task<StartQrLoginResult> StartQrLoginAsync(RequestContext context, ChannelKind kind, Guid channelAccountId, Guid proxyId, CancellationToken ct = default);

    /// <summary>Cancels the caller's in-flight QR login.</summary>
    Task<OpStatus> CancelQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default);

    /// <summary>Lists channel accounts.</summary>
    Task<ListChannelAccountsResult> ListChannelAccountsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Requests disconnection of a channel account.</summary>
    Task<OpStatus> DisconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Requests reconnection of a degraded channel account.</summary>
    Task<OpStatus> ReconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);
}
