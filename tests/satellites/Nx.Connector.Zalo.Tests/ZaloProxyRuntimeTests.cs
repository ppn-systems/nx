// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Security;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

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
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClientFactory _factory = Substitute.For<IZaloClientFactory>();
    private readonly IZaloLeaseManager _leases = Substitute.For<IZaloLeaseManager>();
    private readonly List<(ChannelAccountState State, string Reason)> _states = [];
    private readonly List<ConnectorCommandResultPayloadView> _results = [];
    private ZaloProxyFactory _proxyFactory;
    private ZaloRuntimeRegistry? _registry;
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
        _ = _proxies.SetChannelAccountProxyAsync(_organization, Arg.Any<Guid>(), _proxyId, Arg.Any<MemberId>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(EgressProxyChange.Applied);
        IZaloRuntimeController runtimes = Substitute.For<IZaloRuntimeController>();
        _ = runtimes.StartAsync(_organization, Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(true);

        await this.Login(runtimes).StartAsync(this.LoginCommand(null, _proxyId), default).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, _results[^1].State);
        Assert.Equal(["/qr", "/login"], Paths(server));
        _ = _proxies.Received(1).SetChannelAccountProxyAsync(_organization, Arg.Any<Guid>(), _proxyId, Arg.Any<MemberId>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());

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
    public async Task RetiredAccount_HasNoJobClaimed()
    {
        ZaloOutboundSender sender = new(_jobs, Substitute.For<IMessageActionStore>(), Substitute.For<IMessageStateStore>(), _accounts, Substitute.For<IMediaObjectStore>(), Substitute.For<IZaloSessionProvider>(), _api, _time, TimeSpan.Zero, _logger, mayDeliver: static _ => false);

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().ClaimOutboundJobsAsync(default, default, default, default);
    }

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

                _ = Interlocked.Increment(ref _listeners);
                client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(client, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Connected, null));
                await Task.Delay(Timeout.InfiniteTimeSpan, call.ArgAt<CancellationToken>(2)).ConfigureAwait(false);
            });
        return client;
    }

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
        => new(_accounts, _sessions, _factory, _api, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), _logger), _time, _logger)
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
            ResultJson = proxyId is { } id ? "{\"tosWarningVersion\":2,\"proxyId\":\"" + id.ToString("D") + "\"}" : "{\"tosWarningVersion\":2}",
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

    private ZaloConnectorSupervisor Supervisor(ZaloRuntimeRegistry registry)
    {
        _ = _channelRegistry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<OrganizationId>());
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(new List<(OrganizationId, Guid)> { (_organization, _account) });
        ZaloHistoryCommandHandler history = new(_commands, _api, null, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), _logger), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, _logger);
        ZaloCommandProcessor processor = new(_accounts, _commands, Substitute.For<IMessageStateStore>(), _factory, _api, _sessions, registry, _time, _logger, history);
        ZaloOutboundSender sender = new(_jobs, Substitute.For<IMessageActionStore>(), Substitute.For<IMessageStateStore>(), _accounts, Substitute.For<IMediaObjectStore>(), registry, _api, _time, TimeSpan.Zero, _logger, mayDeliver: registry.CanSend);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([]);
        return new ZaloConnectorSupervisor(_accounts, _channelRegistry, Substitute.For<IPostgresNotificationListener>(), registry, processor, sender, _leases, TimeSpan.FromMinutes(1), _time, _logger, null, null, _proxies);
    }
}
