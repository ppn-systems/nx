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
    public Task<OpStatus> DisconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default)
        => this.SendMutationAsync<DisconnectChannelAccount>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public Task<OpStatus> ReconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default)
        => this.SendMutationAsync<ReconnectChannelAccount>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public Task<OpStatus> SetChannelAccountManagerAsync(Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default)
        => this.SendMutationAsync<SetChannelAccountManager>(req => PopulateSetChannelAccountManager(req, channelAccountId, managerMemberId), ct);

    /// <inheritdoc />
    public Task<OpStatus> ConnectFacebookPageAsync(Guid channelAccountId, string pageId, string displayName, string pageAccessToken, CancellationToken ct = default)
        => this.SendMutationAsync<ConnectFacebookPage>(req => PopulateConnectFacebookPage(req, channelAccountId, pageId, displayName, pageAccessToken), ct);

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

    internal static void PopulateSetChannelAccountManager(SetChannelAccountManager req, Guid channelAccountId, Guid managerMemberId)
    {
        req.ChannelAccountId = channelAccountId;
        req.ManagerMemberId = managerMemberId;
    }

    internal static void PopulateConnectFacebookPage(ConnectFacebookPage req, Guid channelAccountId, string pageId, string displayName, string pageAccessToken)
    {
        req.ChannelAccountId = channelAccountId;
        req.PageId = pageId;
        req.DisplayName = displayName;
        req.PageAccessToken = pageAccessToken;
    }

    internal static ZaloQrLoginSnapshot CopyZaloQrLogin(ZaloQrLoginUpdatedEvent evt)
        => new(
            evt.LoginId,
            evt.Status,
            evt.QrImagePngBase64 ?? string.Empty,
            evt.ExpiresAtUnixMs,
            evt.ChannelAccountId,
            evt.DisplayName ?? string.Empty);
}
