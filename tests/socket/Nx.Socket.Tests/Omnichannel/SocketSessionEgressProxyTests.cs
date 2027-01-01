// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Contracts.Omnichannel.Proxies.C2S;
using Nx.Contracts.Omnichannel.Proxies.S2C;
using Nx.Socket.Omnichannel.Accounts;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel;

public sealed class SocketSessionEgressProxyTests
{
    [Fact]
    public void Requests_CarryEveryField()
    {
        Guid proxyId = Guid.CreateVersion7();
        Guid accountId = Guid.CreateVersion7();
        using UpsertEgressProxy upsert = new();
        ChannelAccountSocketClient.PopulateUpsertEgressProxy(upsert, new EgressProxyDraft(proxyId, "Office", EgressProxyKind.Socks5, "proxy.example", 1080, "user", "secret", true));
        using UpsertEgressProxy copy = UpsertEgressProxy.Deserialize(upsert.Serialize());
        Assert.Equal(
            (proxyId, "Office", EgressProxyKind.Socks5, "proxy.example", 1080, "user", "secret", true),
            (copy.ProxyId, copy.Name, copy.Kind, copy.Host, copy.Port, copy.UserName, copy.Password, copy.RemoveCredentials));

        using DeleteEgressProxy delete = new();
        ChannelAccountSocketClient.PopulateDeleteEgressProxy(delete, proxyId);
        using CheckEgressProxy check = new();
        ChannelAccountSocketClient.PopulateCheckEgressProxy(check, proxyId);
        using SetChannelAccountProxy assign = new();
        ChannelAccountSocketClient.PopulateSetChannelAccountProxy(assign, accountId, proxyId);
        using StartQrLogin login = new();
        ChannelAccountSocketClient.PopulateStartQrLogin(login, ChannelKind.ZaloPersonal, Guid.Empty, proxyId);
        using StartQrLogin loginCopy = StartQrLogin.Deserialize(login.Serialize());
        Assert.Equal(proxyId, delete.ProxyId);
        Assert.Equal(proxyId, check.ProxyId);
        Assert.Equal((accountId, proxyId), (assign.ChannelAccountId, assign.ProxyId));
        Assert.Equal(proxyId, loginCopy.ProxyId);
    }

    [Fact]
    public void ListReply_MapsEveryField_AndADraftShowsNoSecret()
    {
        Guid proxyId = Guid.CreateVersion7();
        using ListEgressProxiesReply reply = new()
        {
            Status = OpStatus.Ok,
            CanStoreCredentials = true,
            ServerCountry = "SG",
            Proxies =
            [
                new EgressProxyWire
                {
                    ProxyId = proxyId,
                    Name = "Office",
                    Kind = EgressProxyKind.Http,
                    Host = "proxy.example",
                    Port = 8080,
                    HasCredentials = true,
                    LastCheckedAtUnixMs = 1_700_000_000_000,
                    LastCheckOutcome = EgressProxyCheckOutcome.Works,
                    AccountCount = 3,
                },
            ],
        };
        using ListEgressProxiesReply copy = ListEgressProxiesReply.Deserialize(reply.Serialize());

        Assert.Equal(
            new EgressProxySnapshot(proxyId, "Office", EgressProxyKind.Http, "proxy.example", 8080, true, 1_700_000_000_000, EgressProxyCheckOutcome.Works, 3),
            Assert.Single(ChannelAccountSocketClient.CopyEgressProxies(copy.Proxies)));
        Assert.Empty(ChannelAccountSocketClient.CopyEgressProxies(null));
        Assert.Equal("SG", copy.ServerCountry);
        Assert.DoesNotContain("secret", new EgressProxyDraft(proxyId, "n", EgressProxyKind.Http, "h", 1, "secretUser", "secret").ToString(), StringComparison.Ordinal);
    }
}
