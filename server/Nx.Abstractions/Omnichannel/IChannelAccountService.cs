// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Channel account management: Zalo QR login and connect, disconnect and reconnect commands. Every operation re-checks permissions server-side.</summary>
public interface IChannelAccountService
{
    /// <summary>Starts a Zalo QR login for the caller's organization.</summary>
    Task<StartZaloQrLoginResult> StartZaloQrLoginAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Cancels the caller's in-flight QR login.</summary>
    Task<OpStatus> CancelZaloQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default);

    /// <summary>Lists channel accounts.</summary>
    Task<ListChannelAccountsResult> ListChannelAccountsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Requests disconnection of a channel account.</summary>
    Task<OpStatus> DisconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Requests reconnection of a degraded channel account.</summary>
    Task<OpStatus> ReconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);
}
