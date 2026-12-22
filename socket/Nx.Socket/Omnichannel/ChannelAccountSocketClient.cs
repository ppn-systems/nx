// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Socket.Abstractions;

namespace Nx.Socket.Omnichannel;

/// <summary>Channel accounts and their linking.</summary>
internal sealed class ChannelAccountSocketClient : IChannelAccountSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ChannelAccountSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<StartQrLoginOutcome> StartQrLoginAsync(ChannelKind kind, Guid channelAccountId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<StartQrLogin, StartQrLoginReply, StartQrLoginOutcome>(
            req => PopulateStartQrLogin(req, kind, channelAccountId),
            static reply => new StartQrLoginOutcome(reply.Status, reply.LoginId),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelQrLoginAsync(Guid loginId, CancellationToken ct = default)
        => _channel.SendMutationAsync<CancelQrLogin>(req => PopulateCancelQrLogin(req, loginId), ct);

    /// <inheritdoc />
    public Task<OpStatus> DisconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DisconnectChannelAccount>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public Task<OpStatus> ReconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default)
        => _channel.SendMutationAsync<ReconnectChannelAccount>(req => PopulateChannelAccountId(req, channelAccountId), ct);

    /// <inheritdoc />
    public Task<OpStatus> SetChannelAccountManagerAsync(Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetChannelAccountManager>(req => PopulateSetChannelAccountManager(req, channelAccountId, managerMemberId), ct);

    /// <inheritdoc />
    public Task<OpStatus> ConnectAccessTokenAccountAsync(ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken, CancellationToken ct = default)
        => _channel.SendMutationAsync<ConnectAccessTokenAccount>(req => PopulateConnectAccessTokenAccount(req, kind, channelAccountId, externalAccountId, displayName, accessToken), ct);

    /// <inheritdoc />
    public IDisposable SubscribeQrLoginUpdated(Action<QrLoginSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<QrLoginUpdatedEvent>(pkt => callback(CopyQrLogin(pkt)));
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

    /// <inheritdoc />
    public Task<ListChannelAccountsOutcome> ListChannelAccountsAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListChannelAccounts, ListChannelAccountsReply, ListChannelAccountsOutcome>(
            static _ => { },
            static reply => new ListChannelAccountsOutcome(reply.Status, CopyChannelAccounts(reply.Accounts), reply.CallerCanManage),
            ct);

    /// <inheritdoc />
    public IDisposable SubscribeChannelAccountStatusChanges(Action<ChannelAccountSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelAccountStatusChangedEvent>(pkt => callback(CopyChannelAccount(pkt.Account)));
    }

    internal static ChannelAccountSnapshot[] CopyChannelAccounts(ChannelAccountWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        ChannelAccountSnapshot[] result = new ChannelAccountSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyChannelAccount(wire[i]);
        }

        return result;
    }

    internal static ChannelAccountSnapshot CopyChannelAccount(ChannelAccountWire w)
        => new(
            w.ChannelAccountId,
            w.Kind,
            w.DisplayName ?? string.Empty,
            w.State,
            w.StateReason ?? string.Empty,
            w.LastConnectedAtUnixMs,
            w.ManagerMemberId);
}
