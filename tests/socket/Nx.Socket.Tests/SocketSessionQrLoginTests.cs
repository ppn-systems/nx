// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionQrLoginTests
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
        ChannelAccountSnapshot row = Assert.Single(ChannelAccountSocketClient.CopyChannelAccounts(rc.Accounts));
        Assert.Equal(
            new ChannelAccountSnapshot(id, ChannelKind.ZaloPersonal, "Zalo A", ChannelAccountState.NeedsRelogin, "session_expired", 1_700_000_000_000),
            row);
        Assert.Empty(ChannelAccountSocketClient.CopyChannelAccounts(null));
        Assert.Empty(ChannelAccountSocketClient.CopyChannelAccounts([]));
    }

    [Fact]
    public void StartQrLogin_PopulatesAndMapsReply()
    {
        Assert.Equal(OmnichannelOpCode.StartQrLogin, StartQrLogin.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.StartQrLoginReply, StartQrLoginReply.StaticOpCode);
        Guid accountId = Guid.CreateVersion7();
        using StartQrLogin req = new();
        ChannelAccountSocketClient.PopulateStartQrLogin(req, ChannelKind.ZaloPersonal, accountId, Guid.Empty);
        using StartQrLogin copy = StartQrLogin.Deserialize(req.Serialize());
        Assert.Equal(accountId, copy.ChannelAccountId);
        Assert.Equal(ChannelKind.ZaloPersonal, copy.Kind);
        using StartQrLogin add = new();
        ChannelAccountSocketClient.PopulateStartQrLogin(add, ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty);
        using StartQrLogin addCopy = StartQrLogin.Deserialize(add.Serialize());
        Assert.Equal(Guid.Empty, addCopy.ChannelAccountId);

        Guid loginId = Guid.CreateVersion7();
        using StartQrLoginReply reply = new() { Status = OpStatus.Ok, LoginId = loginId };
        using StartQrLoginReply rc = StartQrLoginReply.Deserialize(reply.Serialize());
        Assert.Equal(OpStatus.Ok, rc.Status);
        Assert.Equal(loginId, rc.LoginId);
    }

    [Fact]
    public void CancelQrLogin_PopulatesLoginId()
    {
        Assert.Equal(OmnichannelOpCode.CancelQrLogin, CancelQrLogin.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using CancelQrLogin req = new();
        ChannelAccountSocketClient.PopulateCancelQrLogin(req, id);
        using CancelQrLogin copy = CancelQrLogin.Deserialize(req.Serialize());
        Assert.Equal(id, copy.LoginId);
    }

    [Fact]
    public void DisconnectAndReconnect_PopulateChannelAccountId()
    {
        Assert.Equal(OmnichannelOpCode.DisconnectChannelAccount, DisconnectChannelAccount.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ReconnectChannelAccount, ReconnectChannelAccount.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using DisconnectChannelAccount d = new();
        ChannelAccountSocketClient.PopulateChannelAccountId(d, id);
        using DisconnectChannelAccount dc = DisconnectChannelAccount.Deserialize(d.Serialize());
        Assert.Equal(id, dc.ChannelAccountId);
        using ReconnectChannelAccount r = new();
        ChannelAccountSocketClient.PopulateChannelAccountId(r, id);
        using ReconnectChannelAccount rc = ReconnectChannelAccount.Deserialize(r.Serialize());
        Assert.Equal(id, rc.ChannelAccountId);
    }

    [Fact]
    public void QrLoginUpdatedEvent_MapsEveryField()
    {
        Assert.Equal(OmnichannelOpCode.QrLoginUpdatedEvent, QrLoginUpdatedEvent.StaticOpCode);
        Guid loginId = Guid.CreateVersion7();
        Guid accountId = Guid.CreateVersion7();
        using QrLoginUpdatedEvent evt = new()
        {
            LoginId = loginId,
            Status = QrLoginStatus.Pending,
            QrImagePngBase64 = "iVBORw0KGgo=",
            ExpiresAtUnixMs = 1_700_000_180_000,
            ChannelAccountId = accountId,
            DisplayName = "Zalo B",
        };
        using QrLoginUpdatedEvent rc = QrLoginUpdatedEvent.Deserialize(evt.Serialize());
        Assert.Equal(
            new QrLoginSnapshot(loginId, QrLoginStatus.Pending, "iVBORw0KGgo=", 1_700_000_180_000, accountId, "Zalo B"),
            ChannelAccountSocketClient.CopyQrLogin(rc));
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
            new ChannelAccountSnapshot(id, ChannelKind.FacebookPage, "Page", ChannelAccountState.Degraded, "reconnecting", 5),
            ChannelAccountSocketClient.CopyChannelAccount(rc.Account));
    }
}
