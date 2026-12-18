// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<StartZaloQrLoginOutcome> StartZaloQrLoginAsync(Guid channelAccountId, CancellationToken ct = default)
        => this.RequestPooledAsync<StartZaloQrLogin, StartZaloQrLoginReply, StartZaloQrLoginOutcome>(
            req => PopulateStartZaloQrLogin(req, channelAccountId),
            static reply => new StartZaloQrLoginOutcome(reply.Status, reply.LoginId),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelZaloQrLoginAsync(Guid loginId, CancellationToken ct = default)
        => this.SendMutationAsync<CancelZaloQrLogin>(req => PopulateCancelZaloQrLogin(req, loginId), ct);

    /// <inheritdoc />
    public Task<OpStatus> DisconnectOmniChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default)
        => this.SendMutationAsync<DisconnectChannelAccount>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public Task<OpStatus> ReconnectOmniChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default)
        => this.SendMutationAsync<ReconnectChannelAccount>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public IDisposable SubscribeZaloQrLoginUpdated(Action<ZaloQrLoginSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ZaloQrLoginUpdatedEvent>(pkt => callback(CopyZaloQrLogin(pkt)));
    }

    internal static void PopulateStartZaloQrLogin(StartZaloQrLogin req, Guid channelAccountId)
        => req.ChannelAccountId = channelAccountId;

    internal static void PopulateCancelZaloQrLogin(CancelZaloQrLogin req, Guid loginId)
        => req.LoginId = loginId;

    internal static void PopulateChannelAccountId(DisconnectChannelAccount req, Guid channelAccountId)
        => req.ChannelAccountId = channelAccountId;

    internal static void PopulateChannelAccountId(ReconnectChannelAccount req, Guid channelAccountId)
        => req.ChannelAccountId = channelAccountId;

    internal static ZaloQrLoginSnapshot CopyZaloQrLogin(ZaloQrLoginUpdatedEvent evt)
        => new(
            evt.LoginId,
            evt.Status,
            evt.QrImagePngBase64 ?? string.Empty,
            evt.ExpiresAtUnixMs,
            evt.ChannelAccountId,
            evt.DisplayName ?? string.Empty);
}
