// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Tests.Commands;

/// <summary>Each way a QR sign-in can fail ends with a result that says which, and nothing the provider wrote.</summary>
public sealed class ZaloSignInReasonTests : IDisposable
{
    private const string Sentinel = "SENTINEL-0900000000";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloRuntimeController _runtimes = Substitute.For<IZaloRuntimeController>();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();
    private readonly Guid _qrSession = Guid.NewGuid();
    private string _json = string.Empty;

    public ZaloSignInReasonTests()
    {
        _commands.When(c => c.UpdateConnectorCommandAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<ConnectorCommandState>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c => _json = c.ArgAt<string>(3));
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(_qrSession, "qr", "code", _time.GetUtcNow().AddSeconds(100)));
    }

    public void Dispose()
    {
        _protector.Dispose();
        _client.Dispose();
    }

    [Theory]
    [InlineData(null, 503, "ZaloApiException", "provider_unreachable")]
    [InlineData(-1, 500, "ZaloApiException", "provider_unreachable")]
    [InlineData(null, 403, "ZaloApiException", "provider_refused")]
    [InlineData(-1025, null, null, "provider_refused")]
    [InlineData(null, null, "ZaloApiException", "provider_refused")]
    [InlineData(null, null, "HttpRequestException", "provider_unreachable")]
    [InlineData(null, null, "HttpIOException", "provider_unreachable")]
    [InlineData(null, null, "IOException", "provider_unreachable")]
    [InlineData(null, null, "SocketException", "provider_unreachable")]
    [InlineData(null, null, "WebSocketException", "provider_unreachable")]
    [InlineData(null, null, "AuthenticationException", "provider_unreachable")]
    [InlineData(null, null, "TimeoutException", "provider_unreachable")]
    [InlineData(null, null, "TaskCanceledException", "provider_unreachable")]
    [InlineData(null, null, "OperationCanceledException", "provider_unreachable")]
    [InlineData(null, null, "JsonException", null)]
    public void WhatTheLibraryKept_HasOneReason(int? code, int? status, string? type, string? reason)
        => Assert.Equal(reason, ZaloSignInReason.Of(new ZaloLoginFailure(ZaloLoginStep.Confirm, code, status, type)));

    [Fact]
    public void NothingKept_HasNoReason()
        => Assert.Null(ZaloSignInReason.Of((ZaloLoginFailure?)null));

    [Theory]
    [InlineData("refusal", "provider_refused")]
    [InlineData("refusal-403", "provider_refused")]
    [InlineData("server-error", "provider_unreachable")]
    [InlineData("status-404", "provider_refused")]
    [InlineData("status-502", "provider_unreachable")]
    [InlineData("transport", "provider_unreachable")]
    [InlineData("io", "provider_unreachable")]
    [InlineData("client-timeout", "provider_unreachable")]
    [InlineData("call-timeout", "provider_unreachable")]
    [InlineData("other", null)]
    public void WhatACallThrew_HasOneReason(string thrown, string? reason)
        => Assert.Equal(reason, ZaloSignInReason.Of(Thrown(thrown)));

    [Fact]
    public async Task ScanThatProviderRefused_SaysSo()
    {
        this.Poll(ZaloLoginStatus.Failed, new ZaloLoginFailure(ZaloLoginStep.Confirm, -1025, null, null));

        Assert.Equal("provider_refused", await this.SignInAsync().ConfigureAwait(true));
    }

    [Theory]
    [InlineData("refusal", "provider_refused")]
    [InlineData("server-error", "provider_unreachable")]
    [InlineData("transport", "provider_unreachable")]
    [InlineData("call-timeout", "provider_unreachable")]
    public async Task QrThatCannotBeAskedFor_SaysWhy_AndLogsNoText(string thrown, string reason)
    {
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Thrown(thrown));

        Assert.Equal(reason, await this.SignInAsync().ConfigureAwait(true));
        Assert.DoesNotContain(Sentinel, _json, StringComparison.Ordinal);
        Assert.DoesNotContain(_logger.Lines, static l => l.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public async Task QrThatZaloRefuses_LeavesItsCodeForTheOperator()
    {
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ZaloApiException(Sentinel, -7) { HttpStatus = 403 });

        _ = await this.SignInAsync().ConfigureAwait(true);

        _ = Assert.Single(_logger.Lines, static l => l.Contains("(Zalo code -7, HTTP 403, ZaloApiException)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConfirmedScanWithoutASession_SaysMaterialMissing()
    {
        this.Poll(ZaloLoginStatus.Connected, null);

        Assert.Equal("material_missing", await this.SignInAsync().ConfigureAwait(true));
    }

    [Theory]
    [InlineData("refusal", "login_failed")]
    [InlineData("refusal-403", "login_failed")]
    [InlineData("server-error", "provider_unreachable")]
    [InlineData("call-timeout", "provider_unreachable")]
    [InlineData("transport", "provider_unreachable")]
    public async Task SessionThatCannotBeConfirmed_SaysWhy(string thrown, string reason)
    {
        this.ConfirmedScan();
        _ = _api.LoginWithSessionAsync(default!, default, default).ThrowsAsyncForAnyArgs(Thrown(thrown));

        Assert.Equal(reason, await this.SignInAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task AccountThatIsGone_SaysAccountNotFound()
    {
        this.ConfirmedScan();

        Assert.Equal("account_not_found", await this.SignInAsync(_account).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListenerThatCannotStartYet_SaysListenerUnavailable()
    {
        this.ConfirmedScan();

        Assert.Equal("listener_unavailable", await this.SignInAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task StopAfterTheSessionWasStored_SaysStopped()
    {
        this.ConfirmedScan();
        using CancellationTokenSource stop = new();
        _ = _accounts.SetChannelAccountStateAsync(default, default, default, default!, default)
            .ReturnsForAnyArgs(async _ =>
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw new OperationCanceledException(stop.Token);
            });

        Assert.Equal("stopped", await this.SignInAsync(null, stop.Token).ConfigureAwait(true));
    }

    // The account is stored by then, so it is not the sign-in that failed: the connector's fault barrier takes it.
    [Fact]
    public async Task FaultAfterTheSessionWasStored_IsNotBlamedOnTheProvider()
    {
        this.ConfirmedScan();
        _ = _runtimes.StartAsync(default, default, default, default).ThrowsAsyncForAnyArgs(new HttpRequestException(Sentinel));

        _ = await Assert.ThrowsAsync<HttpRequestException>(() => this.SignInAsync()).ConfigureAwait(true);
    }

    // A request that cannot be read is not known to name no proxy, so nothing goes out without one.
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    public async Task RequestThatCannotBeRead_SaysProxyUnavailable_AndAsksForNoQr(string payload)
    {
        Assert.Equal("proxy_unavailable", await this.SignInAsync(payload: payload).ConfigureAwait(true));

        _ = await _client.DidNotReceiveWithAnyArgs().StartQrLoginAsync(default).ConfigureAwait(true);
    }

    private static Exception Thrown(string kind)
        => kind switch
        {
            "refusal" => new ZaloApiException(Sentinel, -1),
            "refusal-403" => new ZaloApiException(Sentinel, null) { HttpStatus = 403 },
            "server-error" => new ZaloApiException(Sentinel, null) { HttpStatus = 503 },
            "status-404" => new HttpRequestException(Sentinel, null, HttpStatusCode.NotFound),
            "status-502" => new HttpRequestException(Sentinel, null, HttpStatusCode.BadGateway),
            "transport" => new HttpRequestException(Sentinel),
            "io" => new IOException(Sentinel),
            "client-timeout" => new TaskCanceledException(Sentinel),
            "call-timeout" => new ProviderCallTimedOutException(),
            _ => new InvalidOperationException(Sentinel),
        };

    private void Poll(ZaloLoginStatus status, ZaloLoginFailure? failure)
        => _ = _client.PollQrStatusAsync(_qrSession, Arg.Any<CancellationToken>())
            .Returns(new ZaloLoginState(_qrSession, status, "name", null, null, failure));

    private void ConfirmedScan()
    {
        this.Poll(ZaloLoginStatus.Connected, null);
        ZaloSessionMaterial material = TestData.Material();
        _ = _client.ConsumePendingMaterial(_qrSession).Returns(material);
        _ = _api.LoginWithSessionAsync(material, Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>()).Returns(TestData.Session(material));
    }

    private async Task<string?> SignInAsync(Guid? targetId = null, CancellationToken stop = default, string payload = "{}")
    {
        IZaloClientFactory clients = Substitute.For<IZaloClientFactory>();
        _ = clients.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        ZaloLoginCommandHandler handler = new(
            _accounts,
            clients,
            _api,
            _protector,
            _runtimes,
            new ZaloAccountAuditor(null, _time, _logger),
            new ZaloCommandResultWriter(_commands, _logger),
            _time,
            _logger);

        await handler.StartAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ChannelKind = ChannelKind.ZaloPersonal,
                ChannelAccountId = targetId,
                Kind = ConnectorCommandKind.BeginLogin,
                State = ConnectorCommandState.Running,
                RequestedByMemberId = MemberId.NewVersion7(),
                PayloadJson = payload,
            },
            stop).ConfigureAwait(false);

        return JsonSerializer.Deserialize(_json, ConnectorCommandJsonContext.Default.ConnectorCommandResultPayload)!.Reason;
    }
}
