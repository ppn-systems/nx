// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Security;
using Nx.Satellites.Http;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Endpoints;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Proxies;

namespace Nx.Connector.Zalo.Tests.Runtime;

public sealed class ZaloEgressProxyTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _proxyId = Guid.CreateVersion7();
    private readonly IEgressProxyStore _store = Substitute.For<IEgressProxyStore>();
    private readonly FakeTimeProvider _time = new();

    [Theory]
    [InlineData(EgressProxyKind.Http)]
    [InlineData(EgressProxyKind.Socks5)]
    public async Task UnusableProxy_NeverLeadsToADirectConnection(EgressProxyKind kind)
    {
        // The target is reachable directly: a proxy object that answered "no proxy" would connect to it.
        using TcpListener target = new(IPAddress.Loopback, 0);
        target.Start();
        await using TestProxy server = TestProxy.Start(kind == EgressProxyKind.Socks5);
        IPAddress[] answer = [IPAddress.Loopback];
        ZaloProxyResolver resolver = new((_, _) => Task.FromResult(answer), static a => a.Equals(IPAddress.Parse("10.0.0.1")));
        using ZaloEgressProxy proxy = await ZaloEgressProxy.OpenAsync(kind, ProxyTestKit.Host, server.Port, null, resolver, _time, default).ConfigureAwait(true);

        answer = [IPAddress.Parse("10.0.0.1")];
        _time.Advance(ZaloEgressProxy.RefreshInterval);
        await ProxyTestKit.WaitUntilAsync(() => proxy.Lost.IsCancellationRequested).ConfigureAwait(true);

        Uri destination = new($"http://127.0.0.1:{((IPEndPoint)target.LocalEndpoint).Port}/");
        Assert.Null(proxy.Address);
        Assert.False(proxy.IsBypassed(destination));
        Assert.NotNull(proxy.GetProxy(destination));
        using SocketsHttpHandler handler = new() { Proxy = proxy };
        using HttpClient client = new(handler);
        _ = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(destination)).ConfigureAwait(true);
        Assert.False(target.Pending());
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    public async Task NameWithAnyInternalAddress_IsRefused(string internalAddress)
    {
        ZaloProxyResolver resolver = new(
            (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse("203.0.113.9"), IPAddress.Parse(internalAddress)]),
            GuardedMediaDownloader.IsForbiddenAddress);

        _ = await Assert.ThrowsAsync<ZaloProxyUnavailableException>(
            () => ZaloEgressProxy.OpenAsync(EgressProxyKind.Http, ProxyTestKit.Host, 8080, null, resolver, _time, default)).ConfigureAwait(true);
    }

    [Fact]
    public async Task UnresolvableName_IsRefused()
    {
        ZaloProxyResolver resolver = new((_, _) => throw new SocketException((int)SocketError.HostNotFound), static _ => false);

        _ = await Assert.ThrowsAsync<ZaloProxyUnavailableException>(
            () => ZaloEgressProxy.OpenAsync(EgressProxyKind.Http, ProxyTestKit.Host, 8080, null, resolver, _time, default)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ChangedDnsAnswer_IsFollowed_WithoutARestart()
    {
        IPAddress[] answer = [IPAddress.Parse("127.0.0.1")];
        ZaloProxyResolver resolver = new((_, _) => Task.FromResult(answer), static _ => false);
        using ZaloEgressProxy proxy = await ZaloEgressProxy.OpenAsync(EgressProxyKind.Http, ProxyTestKit.Host, 8080, null, resolver, _time, default).ConfigureAwait(true);

        answer = [IPAddress.Parse("127.0.0.2")];
        _time.Advance(ZaloEgressProxy.RefreshInterval);

        await ProxyTestKit.WaitUntilAsync(() => proxy.Address?.Host == "127.0.0.2").ConfigureAwait(true);
        Assert.False(proxy.Lost.IsCancellationRequested);
    }

    [Fact]
    public async Task OneFailedLookup_KeepsTheCheckedAddress_AndASecondInARowEndsIt()
    {
        IPAddress[]? answer = [IPAddress.Parse("127.0.0.1")];
        int lookups = 0;
        ZaloProxyResolver resolver = new(
            (_, _) =>
            {
                _ = Interlocked.Increment(ref lookups);
                return answer is null ? throw new SocketException((int)SocketError.TryAgain) : Task.FromResult(answer);
            },
            static _ => false);
        using ZaloEgressProxy proxy = await ZaloEgressProxy.OpenAsync(EgressProxyKind.Http, ProxyTestKit.Host, 8080, null, resolver, _time, default).ConfigureAwait(true);

        async Task LookUp(IPAddress[]? next)
        {
            answer = next;
            int before = Volatile.Read(ref lookups);
            _time.Advance(ZaloEgressProxy.RefreshInterval);
            await ProxyTestKit.WaitUntilAsync(() => Volatile.Read(ref lookups) > before).ConfigureAwait(false);
            await Task.Delay(50).ConfigureAwait(false);
        }

        await LookUp(null).ConfigureAwait(true);
        Assert.Equal("127.0.0.1", proxy.Address?.Host);
        Assert.False(proxy.Lost.IsCancellationRequested);

        // An answer in between starts the count again.
        await LookUp([IPAddress.Parse("127.0.0.2")]).ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => proxy.Address?.Host == "127.0.0.2").ConfigureAwait(true);
        await LookUp(null).ConfigureAwait(true);
        Assert.Equal("127.0.0.2", proxy.Address?.Host);

        await LookUp(null).ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => proxy.Lost.IsCancellationRequested).ConfigureAwait(true);
        Assert.Null(proxy.Address);
    }

    [Theory]
    [InlineData(false, true, 200, EgressProxyCheckOutcome.Works)]
    [InlineData(true, true, 200, EgressProxyCheckOutcome.Works)]
    [InlineData(false, false, 200, EgressProxyCheckOutcome.CredentialsRefused)]
    [InlineData(true, false, 200, EgressProxyCheckOutcome.CredentialsRefused)]
    [InlineData(false, true, 502, EgressProxyCheckOutcome.ProviderUnreachable)]
    [InlineData(true, true, 502, EgressProxyCheckOutcome.ProviderUnreachable)]
    public async Task Check_StoresWhatTheProxyAnswered(bool socks, bool rightPassword, int tunnelStatus, EgressProxyCheckOutcome expected)
    {
        await using TestProxy server = TestProxy.Start(socks, ProxyTestKit.UserName, ProxyTestKit.Password);
        server.TunnelStatus = tunnelStatus;
        using ChaChaProxyCredentialProtector protector = ProxyTestKit.Protector();
        this.Stored(ProxyTestKit.Record(_organization, _proxyId, socks, server.Port, protector, rightPassword ? ProxyTestKit.Password : "wrong"));

        Assert.True(await this.Factory(protector).CheckAsync(_organization, _proxyId, default).ConfigureAwait(true));

        await this.AssertSavedAsync(expected).ConfigureAwait(true);
        if (expected == EgressProxyCheckOutcome.Works)
        {
            Assert.Equal("CONNECT id.zalo.me:443", Assert.Single(server.Requests));
        }
    }

    [Fact]
    public async Task Check_OfAProxyNothingListensOn_IsUnreachable()
    {
        this.Stored(ProxyTestKit.Record(_organization, _proxyId, false, ProxyTestKit.ClosedPort()));

        Assert.True(await this.Factory(null).CheckAsync(_organization, _proxyId, default).ConfigureAwait(true));

        await this.AssertSavedAsync(EgressProxyCheckOutcome.Unreachable).ConfigureAwait(true);
    }

    [Fact]
    public async Task Check_OfAnInternalAddress_IsNotAllowed_AndConnectsNowhere()
    {
        await using TestProxy server = TestProxy.Start(false);
        this.Stored(ProxyTestKit.Record(_organization, _proxyId, false, server.Port));
        ZaloProxyFactory factory = new(_store, null, _time, new ZaloProxyResolver(static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]), GuardedMediaDownloader.IsForbiddenAddress));

        Assert.True(await factory.CheckAsync(_organization, _proxyId, default).ConfigureAwait(true));

        await this.AssertSavedAsync(EgressProxyCheckOutcome.AddressNotAllowed).ConfigureAwait(true);
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData((byte)9)]
    public async Task StoredCredentialsThatCannotBeRead_RefuseTheProxy(byte? otherKey)
    {
        await using TestProxy server = TestProxy.Start(false);
        using ChaChaProxyCredentialProtector written = ProxyTestKit.Protector();
        using ChaChaProxyCredentialProtector? read = otherKey is { } fill ? ProxyTestKit.Protector(fill) : null;
        this.Stored(ProxyTestKit.Record(_organization, _proxyId, false, server.Port, written));
        ZaloProxyFactory factory = this.Factory(read);

        _ = await Assert.ThrowsAsync<ZaloProxyUnavailableException>(() => factory.OpenAsync(_organization, _proxyId, default)).ConfigureAwait(true);
        Assert.True(await factory.CheckAsync(_organization, _proxyId, default).ConfigureAwait(true));
        await this.AssertSavedAsync(EgressProxyCheckOutcome.CredentialsRefused).ConfigureAwait(true);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task MissingProxy_IsRefused()
    {
        ZaloProxyFactory factory = this.Factory(null);

        _ = await Assert.ThrowsAsync<ZaloProxyUnavailableException>(() => factory.OpenAsync(_organization, _proxyId, default)).ConfigureAwait(true);
        Assert.False(await factory.CheckAsync(_organization, _proxyId, default).ConfigureAwait(true));
    }

    [Fact]
    public async Task ZaloClient_StartsTheQrSignInThroughTheProxy()
    {
        await using TestProxy server = TestProxy.Start(false);
        server.TunnelStatus = 502;
        using ZaloEgressProxy proxy = await this.OpenAsync(server).ConfigureAwait(true);
        using IZaloClient client = new ZaloClientFactory().Create(proxy);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));

        _ = await Record.ExceptionAsync(() => client.StartQrLoginAsync(limit.Token)).ConfigureAwait(true);

        Assert.Contains(server.Requests, static r => r.StartsWith("CONNECT id.zalo.me:443", StringComparison.Ordinal));
    }

    [Fact]
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Only the connection is looked at; the fake provider's answers are not Zalo's.")]
    public async Task EverySessionCall_GoesThroughTheSessionsProxy()
    {
        await using TestProxy server = TestProxy.Start(false);
        using ZaloEgressProxy proxy = await this.OpenAsync(server).ConfigureAwait(true);
        ZaloSessionMaterial material = TestData.Material(secret: Convert.ToBase64String(TestData.NewKey()));
        ZaloSession session = TestData.Session(material) with { ServiceMap = new EveryService(), Proxy = proxy };
        ZaloSessionApi api = new();
        QuoteDispatch quote = new("1", "2", "3", "4", "quoted", 1_700_000_000_000);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(60));
        CancellationToken ct = limit.Token;
        (string Name, Func<Task> Call)[] calls =
        [
            ("text", () => api.SendTextAsync(session, "1", ZaloThreadType.User, "x", ct)),
            ("mention", () => api.SendMentionTextAsync(session, "1", ZaloThreadType.Group, "@a x", [new ZaloMention("2", 0, 2)], ct)),
            ("image", () => api.SendImageAsync(session, "1", ZaloThreadType.User, [1, 2, 3], "a.jpg", null, ct)),
            ("profile", () => api.GetUserProfileAsync(session, "1", ct)),
            ("quote", () => api.SendQuoteAsync(session, "1", ZaloThreadType.User, "x", quote, ct)),
            ("reaction", () => api.AddReactionAsync(session, "1", ZaloThreadType.User, "1", "2", ZaloReactionType.Heart, ct)),
            ("seen", () => api.SendSeenAsync(session, "1", ZaloThreadType.User, "1", ct)),
            ("recall", () => api.UndoMessageAsync(session, "1", ZaloThreadType.User, "1", "2", ct)),
            ("groups", () => api.GetAllGroupsAsync(session, ct)),
            ("phone", () => api.FindUserByPhoneAsync(session, "84900000000", ct)),
            ("friend", () => api.SendFriendRequestAsync(session, "1", "hello", ct)),
            ("unfriend", () => api.UndoFriendRequestAsync(session, "1", ct)),
            ("older", () => api.GetOlderGroupMessagesAsync(session, "1", "1", 1, ct)),
            ("login", () => api.LoginWithSessionAsync(material, proxy, ct)),
        ];
        List<string> notThroughProxy = [];

        foreach ((string name, Func<Task> call) in calls)
        {
            int before = server.Requests.Count;
            _ = await Record.ExceptionAsync(call).ConfigureAwait(true);
            if (server.Requests.Count == before)
            {
                notThroughProxy.Add(name);
            }
        }

        Assert.Empty(notThroughProxy);
    }

    private Task<ZaloEgressProxy> OpenAsync(TestProxy server)
        => ZaloEgressProxy.OpenAsync(EgressProxyKind.Http, ProxyTestKit.Host, server.Port, null, ProxyTestKit.Loopback, _time, default);

    private void Stored(EgressProxyRecord record)
        => _ = _store.GetEgressProxyAsync(_organization, _proxyId, Arg.Any<CancellationToken>()).Returns(record);

    private ZaloProxyFactory Factory(ChaChaProxyCredentialProtector? protector)
        => new(_store, protector, _time, ProxyTestKit.Loopback);

    private Task AssertSavedAsync(EgressProxyCheckOutcome expected)
    {
        Assert.Equal(
            expected,
            (EgressProxyCheckOutcome)_store.ReceivedCalls().Single(static c => c.GetMethodInfo().Name == nameof(IEgressProxyStore.SaveProxyCheckAsync)).GetArguments()[3]!);
        _store.ClearReceivedCalls();
        return Task.CompletedTask;
    }

    // Answers every service name with a host that resolves nowhere, so only the proxy can reach it.
    private sealed class EveryService : IReadOnlyDictionary<string, string[]>
    {
        private static readonly string[] s_hosts = ["http://service.invalid"];

        public IEnumerable<string> Keys => [];

        public IEnumerable<string[]> Values => [];

        public int Count => 0;

        public string[] this[string key] => s_hosts;

        public bool ContainsKey(string key) => true;

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out string[] value)
        {
            value = s_hosts;
            return true;
        }

        public IEnumerator<KeyValuePair<string, string[]>> GetEnumerator() => Enumerable.Empty<KeyValuePair<string, string[]>>().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }
}
