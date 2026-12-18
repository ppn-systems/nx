// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

[Collection(PostgresTestGroup.Name)]
[Trait("Category", "Integration")]
public sealed class ZaloCommandProcessorTests : IDisposable
{
    private readonly PostgresFixture _db;
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloRuntimeController _runtimes = Substitute.For<IZaloRuntimeController>();
    private readonly ZaloCommandProcessor _processor;

    public ZaloCommandProcessorTests(PostgresFixture db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _ = _runtimes.StartAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(true);
        _processor = new ZaloCommandProcessor(db.Store, factory, _api, _protector, _runtimes, new FakeTimeProvider(), NullLogger.Instance);
    }

    public void Dispose()
    {
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task QrLogin_CreatesEncryptedAccount_AndTerminalResultHasNoQrImage()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-new");

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        using (JsonDocument result = JsonDocument.Parse(command.ResultJson))
        {
            Assert.Equal("connected", result.RootElement.GetProperty("status").GetString());
            Assert.False(result.RootElement.TryGetProperty("qrImageBase64", out _));
        }

        Assert.DoesNotContain("QR-IMAGE-SENTINEL", command.ResultJson, StringComparison.Ordinal);

        ChannelAccountRecord account = Assert.Single(await _db.Store.ListChannelAccountsAsync(org).ConfigureAwait(true));
        Assert.Equal("uid-new", account.ExternalAccountUid);
        Assert.Equal("Cửa hàng", account.DisplayName);
        Assert.Equal(ChannelAccountState.Connecting, account.State);

        byte[]? blob = await _db.Store.GetSessionMaterialAsync(org, account.Id).ConfigureAwait(true);
        Assert.NotNull(blob);
        Assert.DoesNotContain(TestData.CookieSentinel, Encoding.Latin1.GetString(blob), StringComparison.Ordinal);
        Assert.Equal("uid-new", _protector.Unprotect(org, account.Id, blob).Uid);

        Assert.Contains((org, account.Id), await _db.Store.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal).ConfigureAwait(true));
        _ = _runtimes.Received(1).StartAsync(org, account.Id, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Relogin_WithDifferentUid_FailsUidMismatch_AndKeepsOldMaterial()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-original");
        _ = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);
        ChannelAccountRecord account = Assert.Single(await _db.Store.ListChannelAccountsAsync(org).ConfigureAwait(true));
        byte[] before = (await _db.Store.GetSessionMaterialAsync(org, account.Id).ConfigureAwait(true))!;

        this.FakeSuccessfulScan("uid-someone-else");
        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, account.Id).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        Assert.Contains("uid_mismatch", command.ResultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("qrImageBase64", command.ResultJson, StringComparison.Ordinal);
        byte[] after = (await _db.Store.GetSessionMaterialAsync(org, account.Id).ConfigureAwait(true))!;
        Assert.Equal(before, after);
        ChannelAccountRecord unchanged = Assert.Single(await _db.Store.ListChannelAccountsAsync(org).ConfigureAwait(true));
        Assert.Equal("uid-original", unchanged.ExternalAccountUid);
    }

    [Fact]
    public async Task ExpiredQr_EndsExpired_WithoutQrImage()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(Guid.NewGuid(), "QR-IMAGE-SENTINEL", "code", DateTimeOffset.UtcNow.AddSeconds(100)));
        _ = _client.PollQrStatusAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloLoginState(Guid.NewGuid(), ZaloLoginStatus.Expired, null, null, null));

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Expired, command.State);
        Assert.DoesNotContain("qrImageBase64", command.ResultJson, StringComparison.Ordinal);
        Assert.Empty(await _db.Store.ListChannelAccountsAsync(org).ConfigureAwait(true));
    }

    [Fact]
    public async Task Disconnect_OfAnotherOrganizationsAccount_FailsAndStopsNothing()
    {
        OrganizationId orgA = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        OrganizationId orgB = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        Guid accountA = Guid.CreateVersion7();
        _ = await _db.Store.UpsertChannelAccountAsync(TestData.Account(orgA, accountA)).ConfigureAwait(true);

        ConnectorCommandRecord command = await this.RunCommandAsync(orgB, ConnectorCommandKind.DisconnectAccount, accountA).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        Assert.Contains("account_not_found", command.ResultJson, StringComparison.Ordinal);
        _ = _runtimes.DidNotReceiveWithAnyArgs().StopAsync(default, default);
        ChannelAccountRecord? untouched = await _db.Store.GetChannelAccountAsync(orgA, accountA).ConfigureAwait(true);
        Assert.Equal(ChannelAccountState.Active, untouched!.State);
    }

    [Fact]
    public async Task QrLogin_WhenListenerCannotStart_ReportsFailedNotConnected()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-leased-elsewhere");
        _ = _runtimes.StartAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(false);

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        Assert.Contains("listener_unavailable", command.ResultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("qrImageBase64", command.ResultJson, StringComparison.Ordinal);
    }

    private void FakeSuccessfulScan(string uid)
    {
        Guid qrSession = Guid.NewGuid();
        ZaloSessionMaterial material = TestData.Material(uid);
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(qrSession, "QR-IMAGE-SENTINEL", "code", DateTimeOffset.UtcNow.AddSeconds(100)));
        _ = _client.PollQrStatusAsync(qrSession, Arg.Any<CancellationToken>())
            .Returns(new ZaloLoginState(qrSession, ZaloLoginStatus.Connected, "Cửa hàng", null, null));
        _ = _client.ConsumePendingMaterial(qrSession).Returns(material);
        _ = _api.LoginWithSessionAsync(material, Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(material));
    }

    private async Task<ConnectorCommandRecord> RunCommandAsync(OrganizationId org, ConnectorCommandKind kind, Guid? accountId)
    {
        ConnectorCommandRecord created = await _db.Store.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = org,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = accountId,
            Kind = kind,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = MemberId.NewVersion7(),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        }).ConfigureAwait(false);

        await _processor.ProcessOrganizationAsync(org, default).ConfigureAwait(false);
        await _processor.WhenIdleAsync().ConfigureAwait(false);
        return (await _db.Store.GetConnectorCommandAsync(org, created.Id).ConfigureAwait(false))!;
    }
}
