// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<ListOmniChannelAccountsOutcome> ListOmniChannelAccountsAsync(CancellationToken ct = default)
        => this.RequestPooledAsync<ListChannelAccounts, ListChannelAccountsReply, ListOmniChannelAccountsOutcome>(
            static _ => { },
            static reply => new ListOmniChannelAccountsOutcome(reply.Status, CopyOmniChannelAccounts(reply.Accounts)),
            ct);

    /// <inheritdoc />
    public Task<StartZaloQrLoginOutcome> StartZaloQrLoginAsync(Guid channelAccountId, CancellationToken ct = default)
    {
        if (channelAccountId != Guid.Empty)
        {
            throw new ArgumentException(
                "Re-login of an existing channel account needs the server fix of prompt 32.",
                nameof(channelAccountId));
        }

        return this.RequestPooledAsync<StartZaloQrLogin, StartZaloQrLoginReply, StartZaloQrLoginOutcome>(
            req => PopulateStartZaloQrLogin(req, channelAccountId),
            static reply => new StartZaloQrLoginOutcome(reply.Status, reply.LoginId),
            ct);
    }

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

    /// <inheritdoc />
    public IDisposable SubscribeOmniChannelAccountStatusChanged(Action<OmniChannelAccountSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ChannelAccountStatusChangedEvent>(pkt => callback(CopyOmniChannelAccount(pkt.Account)));
    }

    // Variant B: StartZaloQrLogin has no ChannelAccountId until prompt 32 is merged.
#pragma warning disable IDE0060 // Parameters keep the call site identical to variant A.
    internal static void PopulateStartZaloQrLogin(StartZaloQrLogin req, Guid channelAccountId)
    {
    }
#pragma warning restore IDE0060

    internal static void PopulateCancelZaloQrLogin(CancelZaloQrLogin req, Guid loginId)
        => req.LoginId = loginId;

    internal static void PopulateChannelAccountId(DisconnectChannelAccount req, Guid channelAccountId)
        => req.ChannelAccountId = channelAccountId;

    internal static void PopulateChannelAccountId(ReconnectChannelAccount req, Guid channelAccountId)
        => req.ChannelAccountId = channelAccountId;

    internal static OmniChannelAccountSnapshot CopyOmniChannelAccount(ChannelAccountWire? wire)
        => wire is null
            ? new OmniChannelAccountSnapshot(Guid.Empty, default, string.Empty, default, string.Empty, 0)
            : new OmniChannelAccountSnapshot(
                wire.ChannelAccountId,
                wire.Kind,
                wire.DisplayName ?? string.Empty,
                wire.State,
                wire.StateReason ?? string.Empty,
                wire.LastConnectedAtUnixMs);

    internal static OmniChannelAccountSnapshot[] CopyOmniChannelAccounts(ChannelAccountWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        OmniChannelAccountSnapshot[] result = new OmniChannelAccountSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyOmniChannelAccount(wire[i]);
        }

        return result;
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
