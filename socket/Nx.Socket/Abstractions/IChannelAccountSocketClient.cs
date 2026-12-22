// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Abstractions;

/// <summary>Channel accounts and their linking.</summary>
public interface IChannelAccountSocketClient
{
    /// <summary>Starts a QR login on <paramref name="kind"/>; <see cref="Guid.Empty"/> adds a new account.</summary>
    Task<StartQrLoginOutcome> StartQrLoginAsync(ChannelKind kind, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Cancels a running QR login of the caller.</summary>
    Task<OpStatus> CancelQrLoginAsync(Guid loginId, CancellationToken ct = default);

    /// <summary>Disconnects a channel account (queued; the result is a later state change).</summary>
    Task<OpStatus> DisconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Reconnects a degraded channel account (queued; the result is a later state change).</summary>
    Task<OpStatus> ReconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Appoints or clears (<see cref="Guid.Empty"/>) the manager of a channel account; needs channel account management.</summary>
    Task<OpStatus> SetChannelAccountManagerAsync(Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default);

    /// <summary>Connects an account linked by access token (or replaces the token of an existing one); the token is write-only and never returned.</summary>
    Task<OpStatus> ConnectAccessTokenAccountAsync(ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken, CancellationToken ct = default);

    /// <summary>Subscribes to QR login progress pushes of the caller.</summary>
    IDisposable SubscribeQrLoginUpdated(Action<QrLoginSnapshot> callback);

    /// <summary>Lists the organization's channel accounts; the state reason is empty unless the caller can manage them.</summary>
    Task<ListChannelAccountsOutcome> ListChannelAccountsAsync(CancellationToken ct = default);

    /// <summary>Subscribes to live channel account state pushes.</summary>
    IDisposable SubscribeChannelAccountStatusChanges(Action<ChannelAccountSnapshot> callback);
}
