// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<StartQrLoginOutcome> StartQrLoginAsync(ChannelKind kind, Guid channelAccountId, CancellationToken ct = default)
        => this.RequestPooledAsync<StartQrLogin, StartQrLoginReply, StartQrLoginOutcome>(
            req => PopulateStartQrLogin(req, kind, channelAccountId),
            static reply => new StartQrLoginOutcome(reply.Status, reply.LoginId),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelQrLoginAsync(Guid loginId, CancellationToken ct = default)
        => this.SendMutationAsync<CancelQrLogin>(req => PopulateCancelQrLogin(req, loginId), ct);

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
    public Task<OpStatus> ConnectAccessTokenAccountAsync(ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken, CancellationToken ct = default)
        => this.SendMutationAsync<ConnectAccessTokenAccount>(req => PopulateConnectAccessTokenAccount(req, kind, channelAccountId, externalAccountId, displayName, accessToken), ct);

    /// <inheritdoc />
    public IDisposable SubscribeQrLoginUpdated(Action<QrLoginSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<QrLoginUpdatedEvent>(pkt => callback(CopyQrLogin(pkt)));
    }

    internal static void PopulateStartQrLogin(StartQrLogin req, ChannelKind kind, Guid channelAccountId)
    {
        req.Kind = kind;
        req.ChannelAccountId = channelAccountId;
    }

    internal static void PopulateCancelQrLogin(CancelQrLogin req, Guid loginId)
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

    internal static void PopulateConnectAccessTokenAccount(ConnectAccessTokenAccount req, ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken)
    {
        req.ChannelAccountId = channelAccountId;
        req.Kind = kind;
        req.ExternalAccountId = externalAccountId;
        req.DisplayName = displayName;
        req.AccessToken = accessToken;
    }

    internal static QrLoginSnapshot CopyQrLogin(QrLoginUpdatedEvent evt)
        => new(
            evt.LoginId,
            evt.Status,
            evt.QrImagePngBase64 ?? string.Empty,
            evt.ExpiresAtUnixMs,
            evt.ChannelAccountId,
            evt.DisplayName ?? string.Empty);
}
