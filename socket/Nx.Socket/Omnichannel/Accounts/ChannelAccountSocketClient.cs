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
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Contracts.Omnichannel.Proxies.C2S;
using Nx.Contracts.Omnichannel.Proxies.S2C;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Accounts;

/// <summary>Channel accounts and their linking.</summary>
internal sealed class ChannelAccountSocketClient : IChannelAccountSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ChannelAccountSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<StartQrLoginOutcome> StartQrLoginAsync(ChannelKind kind, Guid channelAccountId, CancellationToken ct = default)
        => this.StartQrLoginAsync(kind, channelAccountId, Guid.Empty, ct);

    /// <inheritdoc />
    public Task<StartQrLoginOutcome> StartQrLoginAsync(ChannelKind kind, Guid channelAccountId, Guid proxyId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<StartQrLogin, StartQrLoginReply, StartQrLoginOutcome>(
            req => PopulateStartQrLogin(req, kind, channelAccountId, proxyId),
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

    /// <inheritdoc />
    public Task<ListEgressProxiesOutcome> ListEgressProxiesAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListEgressProxies, ListEgressProxiesReply, ListEgressProxiesOutcome>(
            static _ => { },
            static reply => new ListEgressProxiesOutcome(reply.Status, CopyEgressProxies(reply.Proxies), reply.CanStoreCredentials, reply.ServerCountry),
            ct);

    /// <inheritdoc />
    public Task<UpsertEgressProxyOutcome> UpsertEgressProxyAsync(EgressProxyDraft proxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        return _channel.RequestPooledAsync<UpsertEgressProxy, UpsertEgressProxyReply, UpsertEgressProxyOutcome>(
            req => PopulateUpsertEgressProxy(req, proxy),
            static reply => new UpsertEgressProxyOutcome(reply.Status),
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteEgressProxyAsync(Guid proxyId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteEgressProxy>(req => PopulateDeleteEgressProxy(req, proxyId), ct);

    /// <inheritdoc />
    public Task<OpStatus> SetChannelAccountProxyAsync(Guid channelAccountId, Guid proxyId, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetChannelAccountProxy>(req => PopulateSetChannelAccountProxy(req, channelAccountId, proxyId), ct);

    /// <inheritdoc />
    public Task<OpStatus> CheckEgressProxyAsync(Guid proxyId, CancellationToken ct = default)
        => _channel.SendMutationAsync<CheckEgressProxy>(req => PopulateCheckEgressProxy(req, proxyId), ct);

    internal static void PopulateUpsertEgressProxy(UpsertEgressProxy req, EgressProxyDraft proxy)
    {
        req.ProxyId = proxy.ProxyId;
        req.Name = proxy.Name;
        req.Kind = proxy.Kind;
        req.Host = proxy.Host;
        req.Port = proxy.Port;
        req.UserName = proxy.UserName;
        req.Password = proxy.Password;
        req.RemoveCredentials = proxy.RemoveCredentials;
    }

    internal static void PopulateDeleteEgressProxy(DeleteEgressProxy req, Guid proxyId)
        => req.ProxyId = proxyId;

    internal static void PopulateCheckEgressProxy(CheckEgressProxy req, Guid proxyId)
        => req.ProxyId = proxyId;

    internal static void PopulateSetChannelAccountProxy(SetChannelAccountProxy req, Guid channelAccountId, Guid proxyId)
    {
        req.ChannelAccountId = channelAccountId;
        req.ProxyId = proxyId;
    }

    internal static EgressProxySnapshot[] CopyEgressProxies(EgressProxyWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        EgressProxySnapshot[] result = new EgressProxySnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            EgressProxyWire w = wire[i];
            result[i] = new EgressProxySnapshot(
                w.ProxyId,
                w.Name ?? string.Empty,
                w.Kind,
                w.Host ?? string.Empty,
                w.Port,
                w.HasCredentials,
                w.LastCheckedAtUnixMs,
                w.LastCheckOutcome,
                w.AccountCount);
        }

        return result;
    }

    internal static void PopulateStartQrLogin(StartQrLogin req, ChannelKind kind, Guid channelAccountId, Guid proxyId)
    {
        req.ProxyId = proxyId;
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
            evt.DisplayName ?? string.Empty,
            evt.Failure);

    /// <inheritdoc />
    public Task<ListChannelAccountsOutcome> ListChannelAccountsAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListChannelAccounts, ListChannelAccountsReply, ListChannelAccountsOutcome>(
            static _ => { },
            static reply => new ListChannelAccountsOutcome(reply.Status, CopyChannelAccounts(reply.Accounts), reply.CallerCanManage, reply.PollFeatures, reply.FriendAnswersEnabled),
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
            w.ManagerMemberId,
            w.EgressProxyId,
            w.DownSinceUnixMs,
            w.IsUnserved);
}
