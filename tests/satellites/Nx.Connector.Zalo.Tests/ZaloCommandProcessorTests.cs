// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Identity;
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
    private readonly RecordingAuditStore _audit = new();
    private readonly ZaloCommandProcessor _processor;

    public ZaloCommandProcessorTests(PostgresFixture db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _ = _runtimes.StartAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(true);
        _processor = new ZaloCommandProcessor(db.Accounts, db.Commands, factory, _api, _protector, _runtimes, new FakeTimeProvider(), NullLogger.Instance, audit: _audit);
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

        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
        Assert.Equal("uid-new", account.ExternalAccountUid);
        Assert.Equal("Cửa hàng", account.DisplayName);
        Assert.Equal(ChannelAccountState.Connecting, account.State);

        byte[]? blob = await _db.Accounts.GetSessionMaterialAsync(org, account.Id).ConfigureAwait(true);
        Assert.NotNull(blob);
        Assert.DoesNotContain(TestData.CookieSentinel, Encoding.Latin1.GetString(blob), StringComparison.Ordinal);
        Assert.Equal("uid-new", _protector.Unprotect(org, account.Id, blob).Uid);

        Assert.Contains((org, account.Id), await _db.Registry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal).ConfigureAwait(true));
        _ = _runtimes.Received(1).StartAsync(org, account.Id, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Relogin_TargetedSameUid_RestoresTheSameAccountRow_AndStartsWithBackfill()
    {
        (OrganizationId org, ChannelAccountRecord account, Guid conversationId) = await this.SeedLoggedOutAccountWithConversationAsync("uid-same", ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-same");

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, account.Id).ConfigureAwait(true);

        await this.AssertAccountRestoredAsync(org, account.Id, conversationId, "uid-same", command).ConfigureAwait(true);
    }

    [Fact]
    public async Task QrLogin_UntargetedScanOfExistingUid_ReusesThatAccountRow()
    {
        (OrganizationId org, ChannelAccountRecord account, Guid conversationId) = await this.SeedLoggedOutAccountWithConversationAsync("uid-scan", ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-scan");

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);

        Assert.DoesNotContain("internal_error", command.ResultJson, StringComparison.Ordinal);
        await this.AssertAccountRestoredAsync(org, account.Id, conversationId, "uid-scan", command).ConfigureAwait(true);
    }

    [Fact]
    public async Task Relogin_WithDifferentUid_IsAccountMismatch_AndChangesNothing()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-original");
        _ = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);
        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
        byte[] before = (await _db.Accounts.GetSessionMaterialAsync(org, account.Id).ConfigureAwait(true))!;
        _runtimes.ClearReceivedCalls();

        this.FakeSuccessfulScan("uid-someone-else");
        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, account.Id).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        using (JsonDocument result = JsonDocument.Parse(command.ResultJson))
        {
            Assert.Equal("account_mismatch", result.RootElement.GetProperty("status").GetString());
            Assert.Equal("uid_mismatch", result.RootElement.GetProperty("reason").GetString());
        }

        Assert.DoesNotContain("qrImageBase64", command.ResultJson, StringComparison.Ordinal);
        byte[] after = (await _db.Accounts.GetSessionMaterialAsync(org, account.Id).ConfigureAwait(true))!;
        Assert.Equal(before, after);
        ChannelAccountRecord unchanged = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
        Assert.Equal("uid-original", unchanged.ExternalAccountUid);
        Assert.Equal(account.State, unchanged.State);
        _ = _runtimes.DidNotReceiveWithAnyArgs().StartAsync(default, default, default, default);
    }

    [Fact]
    public async Task QrLogin_UidThatExistsOnlyInAnotherOrganization_CreatesANewAccountHere()
    {
        OrganizationId orgA = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        OrganizationId orgB = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        Guid accountA = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(orgA, accountA, ChannelAccountState.NeedsRelogin, "uid-shared")).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-shared");

        _ = await this.RunCommandAsync(orgB, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);

        ChannelAccountRecord created = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(orgB).ConfigureAwait(true));
        Assert.NotEqual(accountA, created.Id);
        Assert.Equal("uid-shared", created.ExternalAccountUid);
        ChannelAccountRecord untouched = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(orgA).ConfigureAwait(true));
        Assert.Equal(accountA, untouched.Id);
        Assert.Equal(ChannelAccountState.NeedsRelogin, untouched.State);
    }

    [Fact]
    public async Task Relogin_OfDisabledAccount_SetsConnectingAndStarts()
    {
        (OrganizationId org, ChannelAccountRecord account, _) = await this.SeedLoggedOutAccountWithConversationAsync("uid-off", ChannelAccountState.Disabled).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-off");

        _ = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, account.Id).ConfigureAwait(true);

        ChannelAccountRecord restored = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
        Assert.Equal(ChannelAccountState.Connecting, restored.State);
        _ = _runtimes.Received(1).StartAsync(org, account.Id, true, Arg.Any<CancellationToken>());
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
        Assert.Empty(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
    }

    [Fact]
    public async Task Disconnect_OfAnotherOrganizationsAccount_FailsAndStopsNothing()
    {
        OrganizationId orgA = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        OrganizationId orgB = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        Guid accountA = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(orgA, accountA)).ConfigureAwait(true);

        ConnectorCommandRecord command = await this.RunCommandAsync(orgB, ConnectorCommandKind.DisconnectAccount, accountA).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        Assert.Contains("account_not_found", command.ResultJson, StringComparison.Ordinal);
        _ = _runtimes.DidNotReceiveWithAnyArgs().StopAsync(default, default);
        ChannelAccountRecord? untouched = await _db.Accounts.GetChannelAccountAsync(orgA, accountA).ConfigureAwait(true);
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

    [Fact]
    public async Task Disconnect_WritesOneDisconnectedAuditWithActorAndAccount()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        Guid accountId = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(org, accountId)).ConfigureAwait(true);

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.DisconnectAccount, accountId).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        RecordedEvent audit = Assert.Single(_audit.Events);
        Assert.Equal(org, audit.Organization);
        Assert.Equal(command.RequestedByMemberId, audit.Actor);
        Assert.Equal(AuditAction.ChannelAccountDisconnected, audit.Action);
        Assert.Equal(accountId, audit.AccountId);
    }

    [Fact]
    public async Task QrLogin_NewUid_WritesOneConnectedAudit()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-new");

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);

        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
        RecordedEvent audit = Assert.Single(_audit.Events);
        Assert.Equal(AuditAction.ChannelAccountConnected, audit.Action);
        Assert.Equal(account.Id, audit.AccountId);
        Assert.Equal(command.RequestedByMemberId, audit.Actor);
        this.AssertDetailIsIdsOnly(audit, "uid-audit-new", account.DisplayName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QrLogin_ExistingAccount_WritesOneReloginAudit(bool targeted)
    {
        (OrganizationId org, ChannelAccountRecord account, _) = await this.SeedLoggedOutAccountWithConversationAsync("uid-audit-re", ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-re");

        _ = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, targeted ? account.Id : null).ConfigureAwait(true);

        RecordedEvent audit = Assert.Single(_audit.Events);
        Assert.Equal(AuditAction.ChannelAccountRelogin, audit.Action);
        Assert.Equal(account.Id, audit.AccountId);
        this.AssertDetailIsIdsOnly(audit, "uid-audit-re", account.DisplayName);
    }

    [Fact]
    public async Task RefusedCommands_WriteNoAudit()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-orig");
        _ = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);
        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
        _audit.Events.Clear();

        this.FakeSuccessfulScan("uid-audit-other");
        _ = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, account.Id).ConfigureAwait(true);
        _ = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, Guid.CreateVersion7()).ConfigureAwait(true);
        _ = await this.RunCommandAsync(org, ConnectorCommandKind.DisconnectAccount, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Empty(_audit.Events);
    }

    [Fact]
    public async Task ThrowingAuditStore_DoesNotChangeTheCommandResult()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-throw");
        _audit.Throw = true;

        ConnectorCommandRecord command = await this.RunCommandAsync(org, ConnectorCommandKind.StartQrLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        _ = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true));
        _ = _runtimes.Received(1).StartAsync(org, Arg.Any<Guid>(), false, Arg.Any<CancellationToken>());
    }

    private void AssertDetailIsIdsOnly(RecordedEvent audit, string uid, string displayName)
    {
        string detail = JsonSerializer.Serialize(new { audit.Organization.Value, Actor = audit.Actor?.Value, audit.Action, audit.AccountId });
        Assert.DoesNotContain(uid, detail, StringComparison.Ordinal);
        Assert.DoesNotContain(displayName, detail, StringComparison.Ordinal);
        Assert.DoesNotContain(TestData.CookieSentinel, detail, StringComparison.Ordinal);
    }

    private sealed record RecordedEvent(OrganizationId Organization, MemberId? Actor, AuditAction Action, Guid AccountId);

    private sealed class RecordingAuditStore : IChannelAccountAuditStore
    {
        public List<RecordedEvent> Events { get; } = [];

        public bool Throw { get; set; }

        public Task RecordChannelAccountEventAsync(OrganizationId organizationId, MemberId? actorMemberId, AuditAction action, Guid channelAccountId, DateTimeOffset nowUtc, CancellationToken ct = default)
        {
            if (this.Throw)
            {
                throw new InvalidOperationException("audit store down");
            }

            this.Events.Add(new RecordedEvent(organizationId, actorMemberId, action, channelAccountId));
            return Task.CompletedTask;
        }
    }

    private async Task<(OrganizationId Org, ChannelAccountRecord Account, Guid ConversationId)> SeedLoggedOutAccountWithConversationAsync(string uid, ChannelAccountState state)
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(false);
        ChannelAccountRecord account = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(org, Guid.CreateVersion7(), state, uid)).ConfigureAwait(false);
        ApplyInboundResult inbound = await _db.InboundMessages.ApplyInboundMessageAsync(
            org,
            new InboundMessageInput
            {
                ChannelAccountId = account.Id,
                ProviderThreadId = "thread-1",
                ProviderUserId = "user-1",
                DisplayName = "Khách",
                ProviderMessageId = "m1",
                Body = "xin chào",
                SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
            }).ConfigureAwait(false);
        await _db.Accounts.SaveSessionMaterialAsync(org, account.Id, _protector.Protect(org, account.Id, TestData.Material(uid)), uid, account.DisplayName).ConfigureAwait(false);
        await _db.Accounts.SetChannelAccountStateAsync(org, account.Id, state, "session_expired").ConfigureAwait(false);
        return (org, account, inbound.ConversationId);
    }

    private async Task AssertAccountRestoredAsync(OrganizationId org, Guid accountId, Guid conversationId, string uid, ConnectorCommandRecord command)
    {
        ChannelAccountRecord restored = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(false));
        Assert.Equal(accountId, restored.Id);
        Assert.Equal(uid, restored.ExternalAccountUid);
        Assert.Equal(ChannelAccountState.Connecting, restored.State);
        ConversationRecord? conversation = await _db.Conversations.GetConversationAsync(org, conversationId).ConfigureAwait(false);
        Assert.NotNull(conversation);
        Assert.Equal(accountId, conversation.ChannelAccountId);
        long rows = await _db.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_account WHERE organization_id = '{org.Value}' AND external_account_uid = '{uid}';").ConfigureAwait(false);
        Assert.Equal(1L, rows);
        _ = _runtimes.Received(1).StartAsync(org, accountId, true, Arg.Any<CancellationToken>());

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        using JsonDocument result = JsonDocument.Parse(command.ResultJson);
        Assert.Equal("connected", result.RootElement.GetProperty("status").GetString());
        Assert.Equal(accountId, result.RootElement.GetProperty("channelAccountId").GetGuid());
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
        ConnectorCommandRecord created = await _db.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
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
        return (await _db.Commands.GetConnectorCommandAsync(org, created.Id).ConfigureAwait(false))!;
    }
}
