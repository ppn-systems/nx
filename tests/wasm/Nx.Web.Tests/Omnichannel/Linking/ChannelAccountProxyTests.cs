// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

/// <summary>Proxies on the channel accounts page and in the QR login dialog.</summary>
public sealed class ChannelAccountProxyTests
{
    private static readonly Guid s_office = Guid.CreateVersion7();

    private static IChannelAccountSocketClient Client(params ChannelAccountSnapshot[] accounts)
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(accounts);
        EgressProxySnapshot office = new(s_office, "Office", EgressProxyKind.Http, "proxy.example.com", 8080, false, 0, EgressProxyCheckOutcome.None, 0);
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [office], true)));
        _ = client.SetChannelAccountProxyAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        return client;
    }

    private static ChannelAccountsScreen Screen(IChannelAccountSocketClient client, bool permitted = true)
        => new(() => client, _ => permitted, new FakeTimeProvider());

    private static ChannelAccountSnapshot Account(ChannelKind kind = ChannelKind.ZaloPersonal, Guid proxy = default)
        => ChannelTestSupport.Account("Shop", ChannelAccountState.Active, kind: kind) with { EgressProxyId = proxy };

    [Fact]
    public async Task Names_AreReadOnlyWhenARowHasAProxy_AndOnce()
    {
        IChannelAccountSocketClient without = Client(Account());
        using ChannelAccountsScreen plain = Screen(without);
        await plain.SyncAsync();
        await plain.NameProxiesAsync();
        _ = await without.DidNotReceive().ListEgressProxiesAsync(Arg.Any<CancellationToken>());

        IChannelAccountSocketClient with = Client(Account(proxy: s_office), Account(proxy: Guid.CreateVersion7()));
        using ChannelAccountsScreen screen = Screen(with);
        await screen.SyncAsync();
        await screen.NameProxiesAsync();
        await screen.NameProxiesAsync();

        _ = await with.Received(1).ListEgressProxiesAsync(Arg.Any<CancellationToken>());
        Assert.Equal("Office", screen.Proxies.NameOf(s_office));
    }

    [Fact]
    public async Task WithoutThePermission_NoProxyIsRead()
    {
        IChannelAccountSocketClient client = Client(Account(proxy: s_office));
        using ChannelAccountsScreen screen = Screen(client, permitted: false);

        await screen.SyncAsync();
        await screen.NameProxiesAsync();

        Assert.False(screen.CanManage);
        Assert.Empty(client.ReceivedCalls());
    }

    [Fact]
    public async Task Change_AssignsChangesAndRemoves()
    {
        ChannelAccountSnapshot account = Account();
        IChannelAccountSocketClient client = Client(account);
        using ChannelAccountsScreen screen = Screen(client);
        await screen.SyncAsync();

        await screen.ProxyChange.OpenAsync(account);
        Assert.False(screen.ProxyChange.CanSave);
        screen.ProxyChange.Selected = s_office;
        Assert.True(await screen.ProxyChange.SaveAsync());
        Assert.False(screen.ProxyChange.IsOpen);
        _ = await client.Received(1).SetChannelAccountProxyAsync(account.ChannelAccountId, s_office, Arg.Any<CancellationToken>());

        await screen.ProxyChange.OpenAsync(account with { EgressProxyId = s_office });
        screen.ProxyChange.Selected = Guid.Empty;
        Assert.True(await screen.ProxyChange.SaveAsync());
        _ = await client.Received(1).SetChannelAccountProxyAsync(account.ChannelAccountId, Guid.Empty, Arg.Any<CancellationToken>());
        _ = await client.Received(3).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Change_OfAProxyThatIsGone_StaysOpenAndSaysSo()
    {
        ChannelAccountSnapshot account = Account();
        IChannelAccountSocketClient client = Client(account);
        _ = client.SetChannelAccountProxyAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.NotFound));
        using ChannelAccountsScreen screen = Screen(client);
        await screen.SyncAsync();
        await screen.ProxyChange.OpenAsync(account);
        screen.ProxyChange.Selected = s_office;

        Assert.False(await screen.ProxyChange.SaveAsync());

        Assert.True(screen.ProxyChange.IsOpen);
        Assert.Equal("Channels_Proxy_Gone", screen.ProxyChange.ErrorKey);
        _ = await client.Received(2).ListEgressProxiesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task APlatformWithoutProxies_OffersNothing()
    {
        ChannelAccountSnapshot page = Account(ChannelKind.FacebookPage, s_office);
        IChannelAccountSocketClient client = Client(page);
        using ChannelAccountsScreen screen = Screen(client);
        await screen.SyncAsync();

        await screen.NameProxiesAsync();
        await screen.ProxyChange.OpenAsync(page);

        Assert.False(AccountProxyFlow.Supports(page));
        Assert.False(screen.ProxyChange.IsOpen);
        _ = await client.DidNotReceive().ListEgressProxiesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void AFailingProxy_IsToldApartFromOtherReasons()
    {
        ChannelAccountSnapshot account = Account(proxy: s_office);

        Assert.True(ChannelAccountsScreen.BlamesProxy(account with { StateReason = "proxy_unavailable" }));
        Assert.False(ChannelAccountsScreen.BlamesProxy(account with { StateReason = "connect_failed" }));
    }

    private static (QrLoginFlow Flow, IChannelAccountSocketClient Client, Action<QrLoginSnapshot> Emit) Login(Guid loginId)
    {
        IChannelAccountSocketClient client = Client();
        Action<QrLoginSnapshot>? callback = null;
        _ = client.SubscribeQrLoginUpdated(Arg.Do<Action<QrLoginSnapshot>>(cb => callback = cb)).Returns(Substitute.For<IDisposable>());
        StartQrLoginOutcome ok = new(OpStatus.Ok, loginId);
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(ok));
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(ok));
        QrLoginFlow flow = new(() => client, new FakeTimeProvider(), static () => Task.CompletedTask);
        return (flow, client, e => callback!(e));
    }

    private static async Task StartAsync(QrLoginFlow flow)
    {
        flow.Acknowledged = true;
        await flow.StartAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task NewAccount_DefaultsToNoProxy()
    {
        (QrLoginFlow flow, IChannelAccountSocketClient client, _) = Login(Guid.CreateVersion7());
        flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);

        Assert.True(flow.OffersProxy);
        Assert.Equal(Guid.Empty, flow.ProxyId);
        Assert.Equal("Office", flow.Proxies.NameOf(s_office));
        await StartAsync(flow);

        _ = await client.Received(1).StartQrLoginAsync(ChannelKind.ZaloPersonal, Guid.Empty, Arg.Any<CancellationToken>());
        _ = await client.DidNotReceive().StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NewAccount_WithAProxy_SendsIt_AlsoOnRetry_AndEndsBecauseOfIt()
    {
        Guid loginId = Guid.CreateVersion7();
        (QrLoginFlow flow, IChannelAccountSocketClient client, Action<QrLoginSnapshot> emit) = Login(loginId);
        flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        flow.ProxyId = s_office;
        await StartAsync(flow);

        emit(new QrLoginSnapshot(loginId, QrLoginStatus.Failed, string.Empty, 0, string.Empty, QrLoginFailure.ProxyUnavailable));

        Assert.Equal(QrLoginPhase.Failed, flow.Phase);
        Assert.True(flow.FailedOnProxy);
        Assert.Equal("Channels_Login_ProxyUnavailable", flow.ErrorKey);

        await flow.RetryAsync();
        Assert.False(flow.FailedOnProxy);
        _ = await client.Received(2).StartQrLoginAsync(ChannelKind.ZaloPersonal, Guid.Empty, s_office, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewAccount_WhoseProxyIsGone_SendsNothingUntilItIsChosenAgain(bool serverSaysSo)
    {
        (QrLoginFlow flow, IChannelAccountSocketClient client, _) = Login(Guid.CreateVersion7());
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new StartQrLoginOutcome(OpStatus.NotFound, Guid.Empty)));
        flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        flow.ProxyId = serverSaysSo ? s_office : Guid.CreateVersion7();
        await StartAsync(flow);
        client.ClearReceivedCalls();

        Assert.Equal((QrLoginPhase.Warning, "Channels_Proxy_Gone"), (flow.Phase, flow.ErrorKey));
        Assert.True(flow.MustChooseProxy);
        Assert.False(flow.CanStart);
        await flow.StartAsync();
        await flow.RetryAsync();
        _ = await client.DidNotReceive().StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        _ = await client.DidNotReceive().StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());

        flow.ProxyId = Guid.Empty;
        await flow.StartAsync();
        _ = await client.Received(1).StartQrLoginAsync(ChannelKind.ZaloPersonal, Guid.Empty, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExistingAccount_ShowsItsProxyAndNamesNone()
    {
        (QrLoginFlow flow, IChannelAccountSocketClient client, _) = Login(Guid.CreateVersion7());
        Guid account = Guid.CreateVersion7();
        flow.Open(ChannelKind.ZaloPersonal, account, "Shop", s_office);

        Assert.False(flow.OffersProxy);
        Assert.Equal(s_office, flow.TargetProxyId);
        await StartAsync(flow);

        _ = await client.Received(1).StartQrLoginAsync(ChannelKind.ZaloPersonal, account, Arg.Any<CancellationToken>());
        _ = await client.DidNotReceive().StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void TheScreenThePageUses_HandsItsProxiesToBothDialogs()
    {
        using ChannelAccountsScreen screen = Screen(Client());

        Assert.Same(screen.Proxies, screen.QrLogin.Proxies);
        Assert.Same(screen.Proxies, screen.ProxyChange.Proxies);
    }
}
