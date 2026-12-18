// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Socket.Omnichannel;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionOmniChannelAccountTests
{
    [Fact]
    public void ListChannelAccounts_MapsReply()
    {
        Assert.Equal(OmnichannelOpCode.ListChannelAccounts, ListChannelAccounts.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ListChannelAccountsReply, ListChannelAccountsReply.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using ListChannelAccountsReply reply = new()
        {
            Status = OpStatus.Ok,
            Accounts =
            [
                new ChannelAccountWire
                {
                    ChannelAccountId = id,
                    Kind = ChannelKind.ZaloPersonal,
                    DisplayName = "Zalo A",
                    State = ChannelAccountState.NeedsRelogin,
                    StateReason = "session_expired",
                    LastConnectedAtUnixMs = 1_700_000_000_000,
                },
            ],
        };
        using ListChannelAccountsReply rc = ListChannelAccountsReply.Deserialize(reply.Serialize());
        OmniChannelAccountSnapshot row = Assert.Single(SocketSession.CopyOmniChannelAccounts(rc.Accounts));
        Assert.Equal(
            new OmniChannelAccountSnapshot(id, ChannelKind.ZaloPersonal, "Zalo A", ChannelAccountState.NeedsRelogin, "session_expired", 1_700_000_000_000),
            row);
        Assert.Empty(SocketSession.CopyOmniChannelAccounts(null));
        Assert.Empty(SocketSession.CopyOmniChannelAccounts([]));
        Assert.Equal(string.Empty, SocketSession.CopyOmniChannelAccount(null).DisplayName);
    }

    [Fact]
    public void StartZaloQrLogin_PopulatesAndMapsReply()
    {
        Assert.Equal(OmnichannelOpCode.StartZaloQrLogin, StartZaloQrLogin.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.StartZaloQrLoginReply, StartZaloQrLoginReply.StaticOpCode);
        using StartZaloQrLogin req = new();
        SocketSession.PopulateStartZaloQrLogin(req, Guid.Empty);
        using StartZaloQrLogin copy = StartZaloQrLogin.Deserialize(req.Serialize());
        Assert.NotNull(copy);

        Guid loginId = Guid.CreateVersion7();
        using StartZaloQrLoginReply reply = new() { Status = OpStatus.Ok, LoginId = loginId };
        using StartZaloQrLoginReply rc = StartZaloQrLoginReply.Deserialize(reply.Serialize());
        Assert.Equal(OpStatus.Ok, rc.Status);
        Assert.Equal(loginId, rc.LoginId);
        Assert.False(OmniChannelCapabilities.ZaloRelogin);
    }

    [Fact]
    public async System.Threading.Tasks.Task StartZaloQrLogin_ExistingAccount_ThrowsUntilServerSupportsIt()
    {
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = new Uri("ws://127.0.0.1:1/ws/"), AllowTofuProbe = true });
        _ = await Assert.ThrowsAsync<ArgumentException>(
            () => session.StartZaloQrLoginAsync(Guid.CreateVersion7()));
        await session.DisposeAsync();
    }

    [Fact]
    public void CancelZaloQrLogin_PopulatesLoginId()
    {
        Assert.Equal(OmnichannelOpCode.CancelZaloQrLogin, CancelZaloQrLogin.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using CancelZaloQrLogin req = new();
        SocketSession.PopulateCancelZaloQrLogin(req, id);
        using CancelZaloQrLogin copy = CancelZaloQrLogin.Deserialize(req.Serialize());
        Assert.Equal(id, copy.LoginId);
    }

    [Fact]
    public void DisconnectAndReconnect_PopulateChannelAccountId()
    {
        Assert.Equal(OmnichannelOpCode.DisconnectChannelAccount, DisconnectChannelAccount.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ReconnectChannelAccount, ReconnectChannelAccount.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using DisconnectChannelAccount d = new();
        SocketSession.PopulateChannelAccountId(d, id);
        using DisconnectChannelAccount dc = DisconnectChannelAccount.Deserialize(d.Serialize());
        Assert.Equal(id, dc.ChannelAccountId);
        using ReconnectChannelAccount r = new();
        SocketSession.PopulateChannelAccountId(r, id);
        using ReconnectChannelAccount rc = ReconnectChannelAccount.Deserialize(r.Serialize());
        Assert.Equal(id, rc.ChannelAccountId);
    }

    [Fact]
    public void ZaloQrLoginUpdatedEvent_MapsEveryField()
    {
        Assert.Equal(OmnichannelOpCode.ZaloQrLoginUpdatedEvent, ZaloQrLoginUpdatedEvent.StaticOpCode);
        Guid loginId = Guid.CreateVersion7();
        Guid accountId = Guid.CreateVersion7();
        using ZaloQrLoginUpdatedEvent evt = new()
        {
            LoginId = loginId,
            Status = ZaloQrLoginStatus.Pending,
            QrImagePngBase64 = "iVBORw0KGgo=",
            ExpiresAtUnixMs = 1_700_000_180_000,
            ChannelAccountId = accountId,
            DisplayName = "Zalo B",
        };
        using ZaloQrLoginUpdatedEvent rc = ZaloQrLoginUpdatedEvent.Deserialize(evt.Serialize());
        Assert.Equal(
            new ZaloQrLoginSnapshot(loginId, ZaloQrLoginStatus.Pending, "iVBORw0KGgo=", 1_700_000_180_000, accountId, "Zalo B"),
            SocketSession.CopyZaloQrLogin(rc));
    }

    [Fact]
    public void ChannelAccountStatusChangedEvent_MapsAccount()
    {
        Assert.Equal(OmnichannelOpCode.ChannelAccountStatusChangedEvent, ChannelAccountStatusChangedEvent.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using ChannelAccountStatusChangedEvent evt = new()
        {
            Account = new ChannelAccountWire
            {
                ChannelAccountId = id,
                Kind = ChannelKind.FacebookPage,
                DisplayName = "Page",
                State = ChannelAccountState.Degraded,
                StateReason = "reconnecting",
                LastConnectedAtUnixMs = 5,
            },
        };
        using ChannelAccountStatusChangedEvent rc = ChannelAccountStatusChangedEvent.Deserialize(evt.Serialize());
        Assert.Equal(
            new OmniChannelAccountSnapshot(id, ChannelKind.FacebookPage, "Page", ChannelAccountState.Degraded, "reconnecting", 5),
            SocketSession.CopyOmniChannelAccount(rc.Account));
    }
}
