// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Runtime.Outbound;
using Nx.Infrastructure.Security;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Proxies;
using Nx.Satellites.Runtime.Commands;

namespace Nx.Connector.Zalo.Tests.Runtime;

/// <summary>QR sign-in, listener and restart of accounts with an egress proxy, over real local proxies.</summary>
public sealed class ZaloProxyRuntimeTests : IAsyncLifetime, IDisposable
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly Guid _proxyId = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _sessions = new(TestData.NewKey());
    private readonly ChaChaProxyCredentialProtector _credentials = ProxyTestKit.Protector();
    private readonly CapturingLogger _logger = new();
    private readonly FakeTimeProvider _time = new();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IEgressProxyStore _proxies = Substitute.For<IEgressProxyStore>();
    private readonly IChannelRegistryStore _channelRegistry = Substitute.For<IChannelRegistryStore>();
    private readonly IOrganizationDirectory _organizations = Substitute.For<IOrganizationDirectory>();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClientFactory _factory = Substitute.For<IZaloClientFactory>();
    private readonly IZaloUidLeases _leases = Substitute.For<IZaloUidLeases>();
    private readonly List<(ChannelAccountState State, string Reason)> _states = [];
    private readonly List<ConnectorCommandResultPayloadView> _results = [];
    private ZaloProxyFactory _proxyFactory;
    private ZaloRuntimeRegistry? _registry;
    private readonly ConcurrentQueue<TimeSpan> _timeouts = new();
    private IZaloClient? _lastListener;
    private int _listeners;

    public ZaloProxyRuntimeTests()
    {
        _proxyFactory = new ZaloProxyFactory(_proxies, _credentials, _time, ProxyTestKit.Loopback);
        _ = _leases.TryAcquireAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_sessions.Protect(_organization, _account, TestData.Material()));
        _accounts.When(a => a.SetChannelAccountStateAsync(_organization, Arg.Any<Guid>(), Arg.Any<ChannelAccountState>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c =>
            {
                lock (_states)
                {
                    _states.Add((c.ArgAt<ChannelAccountState>(2), c.ArgAt<string>(3)));
                }
            });

        _ = _accounts.TryCreateProxiedChannelAccountAsync(Arg.Any<ChannelAccountRecord>(), Arg.Any<CancellationToken>()).Returns(true);

        // The confirming login and every restart sign in with one request to the fake provider through the given proxy.
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                // Without a proxy there is nothing to see: the fake provider exists only behind one.
                if (call.ArgAt<IWebProxy?>(1) is { } through)
                {
                    await ProxyTestKit.CallProviderAsync(through, "login", call.ArgAt<CancellationToken>(2)).ConfigureAwait(false);
                }

                return TestData.Session(TestData.Material()) with { Proxy = call.ArgAt<IWebProxy?>(1) };
            });
        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(call => this.Client(call.ArgAt<IWebProxy?>(0)));
        _factory.When(f => f.LimitSilence(Arg.Any<IZaloClient>(), Arg.Any<TimeSpan>())).Do(call => _timeouts.Enqueue(call.ArgAt<TimeSpan>(1)));
    }

    private sealed record ConnectorCommandResultPayloadView(ConnectorCommandState State, string Json);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_registry is not null)
        {
            await _registry.StopAllAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _registry?.Dispose();
        _sessions.Dispose();
        _credentials.Dispose();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task QrSignIn_ConfirmingLogin_AndListener_ReachTheProviderOnlyThroughTheProxy(bool socks, bool credentials)
    {
        await using TestProxy server = TestProxy.Start(socks, credentials ? ProxyTestKit.UserName : null, credentials ? ProxyTestKit.Password : null);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, socks, server.Port, credentials ? _credentials : null));
        this.StoredAccount(_proxyId);
        IZaloRuntimeController runtimes = Substitute.For<IZaloRuntimeController>();
        _ = runtimes.StartAsync(_organization, Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(true);

        await this.Login(runtimes).StartAsync(this.LoginCommand(null, _proxyId), default).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, _results[^1].State);
        Assert.Equal(["/qr", "/login"], Paths(server));
        _ = _accounts.Received(1).TryCreateProxiedChannelAccountAsync(Arg.Is<ChannelAccountRecord>(a => a.EgressProxyId == _proxyId), Arg.Any<CancellationToken>());

        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);

        Assert.Equal(["/qr", "/login", "/login", "/listen"], Paths(server));
        this.AssertNoProxyDetail();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QrSignInWithoutAProxy_OfAnAccountThatHasOne_ConfirmsThroughIt_OrFails(bool usable)
    {
        await using TestProxy server = TestProxy.Start(false);
        if (usable)
        {
            this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        }

        _ = _accounts.FindChannelAccountByExternalUidAsync(_organization, ChannelKind.ZaloPersonal, TestData.Material().Uid, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account) with { EgressProxyId = _proxyId });
        _ = _factory.Create(Arg.Is<IWebProxy?>(static p => p == null)).Returns(_ => this.ClientWithoutNetworkQr());
        IZaloRuntimeController runtimes = Substitute.For<IZaloRuntimeController>();
        _ = runtimes.StartAsync(_organization, Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(true);

        await this.Login(runtimes).StartAsync(this.LoginCommand(null, null), default).ConfigureAwait(true);

        if (usable)
        {
            Assert.Equal(ConnectorCommandState.Succeeded, _results[^1].State);
            Assert.Equal(["/login"], Paths(server));
        }
        else
        {
            Assert.Contains("proxy_unavailable", _results[^1].Json, StringComparison.Ordinal);
            _ = _api.DidNotReceiveWithAnyArgs().LoginWithSessionAsync(default!, default, default);
        }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unreadable")]
    [InlineData("internal")]
    [InlineData("unresolvable")]
    public async Task AccountWhoseProxyCannotBeUsed_IsDegraded_AndNeverConnects(string cause)
    {
        await using TestProxy server = TestProxy.Start(false);
        this.BreakProxy(cause, server.Port);
        this.StoredAccount(_proxyId);

        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => !registry.IsManaged(_account)).ConfigureAwait(true);

        Assert.Equal((ChannelAccountState.Degraded, "proxy_unavailable"), this.LastState());
        _ = _api.DidNotReceiveWithAnyArgs().LoginWithSessionAsync(default!, default, default);
        _ = _factory.DidNotReceiveWithAnyArgs().Create(default);
        // The usual restart delay applies.
        Assert.False(await registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));
        Assert.Empty(server.Requests);
        this.AssertNoProxyDetail();
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unreadable")]
    [InlineData("internal")]
    [InlineData("unresolvable")]
    public async Task QrSignInWhoseProxyCannotBeUsed_EndsWithThatReason_AndNeverConnects(string cause)
    {
        await using TestProxy server = TestProxy.Start(false);
        this.BreakProxy(cause, server.Port);

        await this.Login(Substitute.For<IZaloRuntimeController>()).StartAsync(this.LoginCommand(null, _proxyId), default).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, _results[^1].State);
        Assert.Contains("proxy_unavailable", _results[^1].Json, StringComparison.Ordinal);
        _ = _factory.DidNotReceiveWithAnyArgs().Create(default);
        Assert.Empty(server.Requests);
        this.AssertNoProxyDetail();
    }

    [Theory]
    [InlineData(true, "provider_unreachable")]
    [InlineData(false, "proxy_unavailable")]
    public async Task QrSignInThatGetsAServerError_BlamesTheProxyOnlyWhenItIsBroken(bool works, string reason)
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, works ? server.Port : ProxyTestKit.ClosedPort(), _credentials));
        using IZaloClient client = Substitute.For<IZaloClient>();
        _ = client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ZaloQrSession>(new ZaloApiException("x", null) { HttpStatus = 502 }));
        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(client);

        await this.Login(Substitute.For<IZaloRuntimeController>()).StartAsync(this.LoginCommand(null, _proxyId), default).ConfigureAwait(true);

        Assert.Contains(reason, _results[^1].Json, StringComparison.Ordinal);
    }

    // The proxy is given with a new account, or is the one the scanned account already has.
    [Theory]
    [InlineData(false, "timeout", false, "proxy_unavailable")]
    [InlineData(false, "timeout", true, "provider_unreachable")]
    [InlineData(true, "timeout", false, "proxy_unavailable")]
    [InlineData(true, "timeout", true, "provider_unreachable")]
    [InlineData(false, "io", false, "proxy_unavailable")]
    [InlineData(false, "io", true, "provider_unreachable")]
    [InlineData(true, "io", false, "proxy_unavailable")]
    [InlineData(true, "io", true, "provider_unreachable")]
    public async Task ConfirmationWithoutAnAnswer_BlamesTheProxyOnlyWhenItIsBroken(bool assigned, string thrown, bool works, string reason)
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, works ? server.Port : ProxyTestKit.ClosedPort(), _credentials));
        if (assigned)
        {
            _ = _accounts.FindChannelAccountByExternalUidAsync(_organization, ChannelKind.ZaloPersonal, TestData.Material().Uid, Arg.Any<CancellationToken>())
                .Returns(TestData.Account(_organization, _account) with { EgressProxyId = _proxyId });
        }

        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(_ => this.ClientWithoutNetworkQr());
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ZaloSession>(thrown == "timeout" ? new ProviderCallTimedOutException() : new IOException("x")));

        await this.Login(Substitute.For<IZaloRuntimeController>()).StartAsync(this.LoginCommand(null, assigned ? null : _proxyId), default).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, _results[^1].State);
        Assert.Contains(reason, _results[^1].Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProxyThatIsNotThere_EndsTheSignInAndTheRuntime_WithThatReason()
    {
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, ProxyTestKit.ClosedPort(), _credentials));
        this.StoredAccount(_proxyId);

        await this.Login(Substitute.For<IZaloRuntimeController>()).StartAsync(this.LoginCommand(null, _proxyId), default).ConfigureAwait(true);
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => !registry.IsManaged(_account)).ConfigureAwait(true);

        Assert.Contains("proxy_unavailable", _results[^1].Json, StringComparison.Ordinal);
        Assert.Equal((ChannelAccountState.Degraded, "proxy_unavailable"), this.LastState());
        this.AssertNoProxyDetail();
    }

    [Fact]
    public async Task ChangedAssignmentOrProxy_RestartsTheRunningAccountOnce_AndARenameOrCheckDoesNot()
    {
        await using TestProxy server = TestProxy.Start(false);
        Guid other = Guid.CreateVersion7();
        this.StoredAccount(null);
        EgressProxyRecord record = ProxyTestKit.Record(_organization, _proxyId, false, server.Port);
        this.StoredProxy(record);
        this.Binding(null, 0);
        ZaloRuntimeRegistry registry = this.Registry();
        using ZaloConnectorSupervisor supervisor = this.Supervisor(registry);

        await supervisor.SweepAsync(default).ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);
        await this.AssertSweepRestartsAsync(supervisor, registry, 1).ConfigureAwait(true);

        // Assigned.
        this.StoredAccount(_proxyId);
        this.Binding(_proxyId, 1);
        await this.AssertSweepRestartsAsync(supervisor, registry, 2).ConfigureAwait(true);
        Assert.Contains("/listen", Paths(server));

        // Renamed and checked: the revision stays.
        this.StoredProxy(record with { Name = "Renamed", CheckOutcome = Contracts.Omnichannel.Proxies.EgressProxyCheckOutcome.Works });
        await this.AssertSweepRestartsAsync(supervisor, registry, 2).ConfigureAwait(true);

        // Address or credentials changed.
        this.StoredProxy(record with { Revision = 2 });
        this.Binding(_proxyId, 2);
        await this.AssertSweepRestartsAsync(supervisor, registry, 3).ConfigureAwait(true);

        // Another proxy, then none.
        _ = _proxies.GetEgressProxyAsync(_organization, other, Arg.Any<CancellationToken>()).Returns(record with { Id = other });
        this.StoredAccount(other);
        this.Binding(other, 1);
        await this.AssertSweepRestartsAsync(supervisor, registry, 4).ConfigureAwait(true);
        this.StoredAccount(null);
        this.Binding(null, 0);
        await this.AssertSweepRestartsAsync(supervisor, registry, 5).ConfigureAwait(true);

        // Never a fault: no other state than active was written.
        lock (_states)
        {
            Assert.All(_states, static s => Assert.Equal(ChannelAccountState.Active, s.State));
        }

        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobsAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task ChangedProxy_EndsTheWaitOfADegradedAccount()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.BreakProxy("missing", server.Port);
        this.StoredAccount(_proxyId);
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => !registry.IsManaged(_account)).ConfigureAwait(true);
        Assert.False(await registry.ResumeAsync(_organization, _account, default, new EgressProxyBinding(_proxyId, 0)).ConfigureAwait(true));

        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));

        Assert.True(await registry.ResumeAsync(_organization, _account, default, new EgressProxyBinding(_proxyId, 1)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ChangedProxy_SetsTheSilenceTimeoutBack_AndTheSameOneKeepsIt()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        this.StoredAccount(_proxyId);
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);
        Report(_lastListener!, ZaloConnectionStatus.Disconnected);

        await registry.RestartForProxyAsync(_organization, _account, default).ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => _timeouts.Count == 3).ConfigureAwait(true);
        this.StoredAccount(null);
        await registry.RestartForProxyAsync(_organization, _account, default).ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => _timeouts.Count == 4).ConfigureAwait(true);

        Assert.Equal(
            [TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(3)],
            _timeouts);
    }

    [Fact]
    public async Task ConnectionEndedForItsProxy_IsLoggedAsALoss()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        this.StoredAccount(_proxyId);
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);

        registry.RefuseProxy(_account);
        await ProxyTestKit.WaitUntilAsync(() => !registry.IsManaged(_account)).ConfigureAwait(true);

        _ = Assert.Single(_logger.Lines, static line => line.Contains("lost its connection", StringComparison.Ordinal));
        this.AssertNoProxyDetail();
    }

    [Fact]
    public async Task RetiredAccount_HasNoJobClaimed()
    {
        ZaloOutboundDelivery sender = new(_jobs, Substitute.For<IReactionJobStore>(), Substitute.For<IChannelMessageStateStore>(), _accounts, Substitute.For<IMediaObjectStore>(), Substitute.For<IZaloSessionProvider>(), _api, _time, TimeSpan.Zero, _logger, mayDeliver: static _ => false);

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
    }

    /// <summary>A real CONNECT or SOCKS5 refusal, raised by the real Zalo.Net client.</summary>
    [Theory]
    [InlineData(false, "password", 200)]
    [InlineData(false, null, 403)]
    [InlineData(false, null, 502)]
    [InlineData(true, "password", 200)]
    [InlineData(true, null, 502)]
    public async Task RefusedTunnel_IsAProxyFailure_InTheSignInAndTheRuntime(bool socks, string? wrongPassword, int tunnelStatus)
    {
        await using TestProxy server = TestProxy.Start(socks, ProxyTestKit.UserName, ProxyTestKit.Password);
        server.TunnelStatus = tunnelStatus;
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, socks, server.Port, _credentials, wrongPassword ?? ProxyTestKit.Password));
        this.StoredAccount(_proxyId);
        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(static call => new ZaloClientFactory().Create(call.ArgAt<IWebProxy?>(0)));
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(static call => new ZaloSessionApi().LoginWithSessionAsync(call.ArgAt<ZaloSessionMaterial>(0), call.ArgAt<IWebProxy?>(1), call.ArgAt<CancellationToken>(2)));

        await this.Login(Substitute.For<IZaloRuntimeController>()).StartAsync(this.LoginCommand(null, _proxyId), default).ConfigureAwait(true);
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => !registry.IsManaged(_account)).ConfigureAwait(true);

        Assert.Contains("proxy_unavailable", _results[^1].Json, StringComparison.Ordinal);
        Assert.Equal((ChannelAccountState.Degraded, "proxy_unavailable"), this.LastState());
        this.AssertNoProxyDetail();
    }

    [Fact]
    public async Task ReconnectingThroughAProxyThatRefuses_SaysProxyUnavailable()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        this.StoredAccount(_proxyId);
        IZaloClient? listener = null;
        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(call => listener = this.Client(call.ArgAt<IWebProxy?>(0)));
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);

        server.TunnelStatus = 502;
        listener!.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(listener, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Reconnecting, null));
        await ProxyTestKit.WaitUntilAsync(() => this.LastState().State == ChannelAccountState.Degraded).ConfigureAwait(true);

        Assert.Equal("proxy_unavailable", this.LastState().Reason);
    }

    [Fact]
    public async Task LostProxyAddress_EndsTheRunningListener()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        this.StoredAccount(_proxyId);
        bool internalNow = false;
        _proxyFactory = new ZaloProxyFactory(_proxies, _credentials, _time, new ZaloProxyResolver(
            static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]),
            _ => Volatile.Read(ref internalNow)));
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);

        Volatile.Write(ref internalNow, true);
        _time.Advance(ZaloEgressProxy.RefreshInterval);
        await ProxyTestKit.WaitUntilAsync(() => !registry.IsManaged(_account)).ConfigureAwait(true);

        Assert.Equal((ChannelAccountState.Degraded, "proxy_unavailable"), this.LastState());
    }

    [Theory]
    [InlineData(false, 200, false)]
    [InlineData(false, 502, true)]
    [InlineData(true, 502, true)]
    [InlineData(false, 0, true)] // The proxy is gone: its port refuses the connection.
    public async Task Send_IsRetriedOnlyWhenTheTunnelNeverOpened(bool socks, int tunnelStatus, bool neverOpened)
    {
        await using TestProxy server = TestProxy.Start(socks);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, socks, server.Port));
        this.StoredAccount(_proxyId);
        ZaloSession session = TestData.Session(TestData.Material(secret: Convert.ToBase64String(TestData.NewKey()))) with
        {
            ServiceMap = new Dictionary<string, string[]> { ["chat"] = ["https://service.invalid"] },
        };
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call => session with { Proxy = call.ArgAt<IWebProxy?>(1) });
        _ = _api.SendTextAsync(default!, default!, default, default!, default).ReturnsForAnyArgs(static call => new ZaloSessionApi().SendTextAsync(
            call.ArgAt<ZaloSession>(0), call.ArgAt<string>(1), call.ArgAt<ZaloThreadType>(2), call.ArgAt<string>(3), call.ArgAt<CancellationToken>(4)));
        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(_ => this.Client(null));
        ZaloRuntimeRegistry registry = this.Registry();
        Assert.True(await registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);
        server.TunnelStatus = tunnelStatus;
        if (tunnelStatus == 0)
        {
            await server.DisposeAsync().ConfigureAwait(true);
        }

        OutboundJobRecord job = this.Job();
        this.Claimable(job);
        ZaloOutboundDelivery sender = this.Sender(registry);

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(
            _organization,
            job.Id,
            neverOpened ? OutboundFailureCodes.TransportError : OutboundFailureCodes.SendOutcomeUnknown,
            Arg.Is<DateTimeOffset?>(retryAt => retryAt != null == neverOpened),
            Arg.Any<CancellationToken>());
        if (neverOpened)
        {
            await ProxyTestKit.WaitUntilAsync(() => !registry.IsManaged(_account)).ConfigureAwait(true);
            Assert.Equal((ChannelAccountState.Degraded, "proxy_unavailable"), this.LastState());
        }
        else
        {
            Assert.True(registry.CanSend(_account));
        }

        this.AssertNoProxyDetail();
    }

    [Fact]
    public async Task ProxyRestart_LetsTheSendingPassFinish_AndStartsNoFurtherJob()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        this.StoredAccount(null);
        this.Binding(null, 0);
        TaskCompletionSource<ZaloSendResult> sending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(default!, default!, default, default!, default).ReturnsForAnyArgs(_ => sending.Task);
        ZaloRuntimeRegistry registry = this.Registry();
        ZaloOutboundDelivery sender = this.Sender(registry);
        using ZaloConnectorSupervisor supervisor = this.Supervisor(registry, sender);
        await supervisor.SweepAsync(default).ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account)).ConfigureAwait(true);
        this.Claimable(this.Job(), this.Job());
        Task pass = sender.ProcessAccountAsync(_organization, _account, default);
        await ProxyTestKit.WaitUntilAsync(() => _api.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == nameof(IZaloSessionApi.SendTextAsync))).ConfigureAwait(true);

        this.StoredAccount(_proxyId);
        this.Binding(_proxyId, 1);
        Task sweep = supervisor.SweepAsync(default);
        await Task.Delay(300).ConfigureAwait(true);

        // The old session is still sending: the account is not replaced under it.
        Assert.False(sweep.IsCompleted);
        Assert.Equal(1, Volatile.Read(ref _listeners));

        sending.SetResult(new ZaloSendResult("m-1", "c-1"));
        await pass.ConfigureAwait(true);
        await sweep.ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => Volatile.Read(ref _listeners) == 2).ConfigureAwait(true);
        _ = _api.ReceivedWithAnyArgs(1).SendTextAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task QrReLogin_OfAnAccountWithAProxy_GoesThroughIt()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        this.StoredAccount(_proxyId);
        IZaloRuntimeController runtimes = Substitute.For<IZaloRuntimeController>();
        _ = runtimes.StartAsync(_organization, _account, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(true);

        await this.Login(runtimes).StartAsync(this.LoginCommand(_account, null), default).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, _results[^1].State);
        Assert.Equal(["/qr", "/login"], Paths(server));
    }

    [Fact]
    public async Task QrReLogin_WhoseAssignmentChangesDuringTheScan_EndsWithTheProxyReason()
    {
        ChannelAccountRecord direct = TestData.Account(_organization, _account);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(direct, direct with { EgressProxyId = _proxyId });
        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(_ => this.ClientWithoutNetworkQr());

        await this.Login(Substitute.For<IZaloRuntimeController>()).StartAsync(this.LoginCommand(_account, null), default).ConfigureAwait(true);

        Assert.Contains("proxy_unavailable", _results[^1].Json, StringComparison.Ordinal);
        _ = _api.DidNotReceiveWithAnyArgs().LoginWithSessionAsync(default!, default, default);
    }

    [Fact]
    public async Task ProxyDeletedDuringTheScan_LeavesNoAccountBehind()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        _ = _accounts.TryCreateProxiedChannelAccountAsync(Arg.Any<ChannelAccountRecord>(), Arg.Any<CancellationToken>()).Returns(false);

        await this.Login(Substitute.For<IZaloRuntimeController>()).StartAsync(this.LoginCommand(null, _proxyId), default).ConfigureAwait(true);

        Assert.Contains("proxy_unavailable", _results[^1].Json, StringComparison.Ordinal);
        _ = _accounts.Received(1).TryCreateProxiedChannelAccountAsync(Arg.Is<ChannelAccountRecord>(a => a.EgressProxyId == _proxyId), Arg.Any<CancellationToken>());
        _ = _accounts.DidNotReceiveWithAnyArgs().UpsertChannelAccountAsync(default!, default);
        _ = _accounts.DidNotReceiveWithAnyArgs().SaveSessionMaterialAsync(default, default, default!, default!, default!, default);
    }

    [Fact]
    public async Task CheckProxyCommand_ChecksTheNamedProxy_AndSaysSoWhenItIsGone()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        _commands.When(c => c.UpdateConnectorCommandAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<ConnectorCommandState>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c => _results.Add(new ConnectorCommandResultPayloadView(c.ArgAt<ConnectorCommandState>(2), c.ArgAt<string>(3))));
        ZaloProxyCheckCommandHandler handler = new(_proxyFactory, new ZaloCommandResultWriter(_commands, _logger));

        await handler.RunAsync(this.CheckCommand(_proxyId), default).ConfigureAwait(true);
        await handler.RunAsync(this.CheckCommand(Guid.CreateVersion7()), default).ConfigureAwait(true);

        _ = _proxies.Received(1).SaveProxyCheckAsync(_organization, _proxyId, 1, Contracts.Omnichannel.Proxies.EgressProxyCheckOutcome.Works, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        Assert.Equal([ConnectorCommandState.Succeeded, ConnectorCommandState.Failed], _results.Select(static r => r.State));
        Assert.Contains("proxy_not_found", _results[^1].Json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    public async Task CheckProxyCommand_ThatCannotBeRead_SaysProxyNotFound_AndReadsNoProxy(string payload)
    {
        _commands.When(c => c.UpdateConnectorCommandAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<ConnectorCommandState>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c => _results.Add(new ConnectorCommandResultPayloadView(c.ArgAt<ConnectorCommandState>(2), c.ArgAt<string>(3))));
        ZaloProxyCheckCommandHandler handler = new(_proxyFactory, new ZaloCommandResultWriter(_commands, _logger));

        await handler.RunAsync(this.CheckCommand(Guid.CreateVersion7()) with { PayloadJson = payload }, default).ConfigureAwait(true);

        Assert.Contains("proxy_not_found", _results[^1].Json, StringComparison.Ordinal);
        Assert.Empty(_proxies.ReceivedCalls());
    }

    private ConnectorCommandRecord CheckCommand(Guid proxyId)
        => this.LoginCommand(null, proxyId) with { Kind = ConnectorCommandKind.CheckProxy };

    private OutboundJobRecord Job()
        => new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
        };

    private void Claimable(params OutboundJobRecord[] jobs)
    {
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(jobs, Array.Empty<OutboundJobRecord>());
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        foreach (OutboundJobRecord job in jobs)
        {
            _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                .Returns(new OutboundDispatch(_account, job.MessageId, "9", "x", null));
        }
    }

    private ZaloOutboundDelivery Sender(ZaloRuntimeRegistry registry)
        => new(_jobs, Substitute.For<IReactionJobStore>(), Substitute.For<IChannelMessageStateStore>(), _accounts, Substitute.For<IMediaObjectStore>(), registry, _api, _time, TimeSpan.Zero, _logger, mayDeliver: registry.CanSend, proxyRefused: registry.RefuseProxy);

    private static List<string> Paths(TestProxy server)
        => [.. server.Requests.Where(static r => !r.StartsWith("CONNECT ", StringComparison.Ordinal)).Select(static r => r[r.LastIndexOf('/')..])];

    private async Task AssertSweepRestartsAsync(ZaloConnectorSupervisor supervisor, ZaloRuntimeRegistry registry, int listeners)
    {
        await supervisor.SweepAsync(default).ConfigureAwait(false);
        await ProxyTestKit.WaitUntilAsync(() => registry.CanSend(_account) && Volatile.Read(ref _listeners) >= listeners).ConfigureAwait(false);
        await supervisor.SweepAsync(default).ConfigureAwait(false);
        Assert.Equal(listeners, Volatile.Read(ref _listeners));
    }

    private IZaloClient Client(IWebProxy? proxy)
    {
        IZaloClient client = Substitute.For<IZaloClient>();
        Guid qr = Guid.NewGuid();
        _ = client.StartQrLoginAsync(Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await ProxyTestKit.CallProviderAsync(proxy, "qr", call.Arg<CancellationToken>()).ConfigureAwait(false);
            return new ZaloQrSession(qr, "image", "code", _time.GetUtcNow().AddSeconds(100));
        });
        _ = client.PollQrStatusAsync(qr, Arg.Any<CancellationToken>()).Returns(new ZaloLoginState(qr, ZaloLoginStatus.Connected, "name", null, null));
        _ = client.ConsumePendingMaterial(qr).Returns(TestData.Material());
        _ = client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                IWebProxy? used = call.ArgAt<IWebProxy?>(1);
                if (used is not null)
                {
                    await ProxyTestKit.CallProviderAsync(used, "listen", call.ArgAt<CancellationToken>(2)).ConfigureAwait(false);
                }

                _ = call.ArgAt<CancellationToken>(2).Register(() => Report(client, ZaloConnectionStatus.Disconnected));
                _lastListener = client;
                _ = Interlocked.Increment(ref _listeners);
                client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(client, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Connected, null));
                await Task.Delay(Timeout.InfiniteTimeSpan, call.ArgAt<CancellationToken>(2)).ConfigureAwait(false);
            });
        return client;
    }

    private static void Report(IZaloClient client, ZaloConnectionStatus status)
        => client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(client, new ZaloSessionStatusChanged("uid-1", status, null));

    private IZaloClient ClientWithoutNetworkQr()
    {
        IZaloClient client = Substitute.For<IZaloClient>();
        Guid qr = Guid.NewGuid();
        _ = client.StartQrLoginAsync(Arg.Any<CancellationToken>()).Returns(new ZaloQrSession(qr, "image", "code", _time.GetUtcNow().AddSeconds(100)));
        _ = client.PollQrStatusAsync(qr, Arg.Any<CancellationToken>()).Returns(new ZaloLoginState(qr, ZaloLoginStatus.Connected, "name", null, null));
        _ = client.ConsumePendingMaterial(qr).Returns(TestData.Material());
        return client;
    }

    private void StoredProxy(EgressProxyRecord record)
        => _ = _proxies.GetEgressProxyAsync(_organization, _proxyId, Arg.Any<CancellationToken>()).Returns(record);

    private void BreakProxy(string cause, int port)
    {
        switch (cause)
        {
            case "unreadable":
                using (ChaChaProxyCredentialProtector other = ProxyTestKit.Protector(9))
                {
                    this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, port, other));
                }

                break;
            case "internal":
            case "unresolvable":
                this.StoredProxy(ProxyTestKit.Record(_organization, _proxyId, false, port));
                _proxyFactory = new ZaloProxyFactory(_proxies, _credentials, _time, new ZaloProxyResolver(
                    (_, _) => Task.FromResult<IPAddress[]>(cause == "internal" ? [IPAddress.Loopback] : []),
                    Satellites.Http.GuardedMediaDownloader.IsForbiddenAddress));
                break;
            default:
                // No such proxy in this organization.
                break;
        }
    }

    private void StoredAccount(Guid? proxyId)
    {
        ChannelAccountRecord account = TestData.Account(_organization, _account) with { EgressProxyId = proxyId };
        _ = _accounts.GetChannelAccountAsync(_organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(account);
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>()).Returns([account]);
    }

    private void Binding(Guid? proxyId, int revision)
        => _ = _proxies.ListProxyBindingsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, EgressProxyBinding> { [_account] = new EgressProxyBinding(proxyId, revision) });

    private (ChannelAccountState State, string Reason) LastState()
    {
        lock (_states)
        {
            return _states[^1];
        }
    }

    // Neither a log line nor a command result names the proxy's host, user or password.
    private void AssertNoProxyDetail()
    {
        foreach (string text in _logger.Lines.Concat(_results.Select(static r => r.Json)))
        {
            Assert.DoesNotContain("SENTINEL", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("127.0.0.", text, StringComparison.Ordinal);
        }
    }

    private ZaloRuntimeServices Services()
        => new(_accounts, _sessions, _factory, _api, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), _logger, TestData.Recalls()), _time, _logger)
        {
            Proxies = _proxyFactory,
        };

    private ZaloRuntimeRegistry Registry() => _registry ??= new ZaloRuntimeRegistry(this.Services(), _leases, 10);

    private ConnectorCommandRecord LoginCommand(Guid? accountId, Guid? proxyId)
        => new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = accountId,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            PayloadJson = proxyId is { } id ? "{\"tosWarningVersion\":2,\"proxyId\":\"" + id.ToString("D") + "\"}" : "{\"tosWarningVersion\":2}",
            CreatedAt = _time.GetUtcNow(),
            ExpiresAt = _time.GetUtcNow().AddMinutes(5),
        };

    private ZaloLoginCommandHandler Login(IZaloRuntimeController runtimes)
    {
        _commands.When(c => c.UpdateConnectorCommandAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<ConnectorCommandState>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c => _results.Add(new ConnectorCommandResultPayloadView(c.ArgAt<ConnectorCommandState>(2), c.ArgAt<string>(3))));
        return new ZaloLoginCommandHandler(
            _accounts,
            _factory,
            _api,
            _sessions,
            runtimes,
            new ZaloAccountAuditor(null, _time, _logger),
            new ZaloCommandResultWriter(_commands, _logger),
            _time,
            _logger,
            proxies: _proxyFactory,
            proxyAssignments: _proxies);
    }

    private ZaloConnectorSupervisor Supervisor(ZaloRuntimeRegistry registry, ZaloOutboundDelivery? outbound = null)
    {
        _ = _organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<OrganizationId>());
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(new List<(OrganizationId, Guid)> { (_organization, _account) });
        ZaloHistoryCommandHandler history = new(_commands, _api, null, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), _logger, TestData.Recalls()), new ZaloAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, _logger);
        ConnectorCommandPump processor = TestCommands.Pump(_accounts, _commands, Substitute.For<IChannelMessageStateStore>(), _factory, _api, _sessions, registry, _time, _logger, history);
        if (outbound is null)
        {
            _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([]);
        }

        ZaloOutboundDelivery sender = outbound ?? this.Sender(registry);
        return new ZaloConnectorSupervisor(_accounts, _channelRegistry, _organizations, Substitute.For<IPostgresNotificationListener>(), registry, processor, sender, _leases, TimeSpan.FromMinutes(1), _time, _logger, null, null, _proxies);
    }
}
