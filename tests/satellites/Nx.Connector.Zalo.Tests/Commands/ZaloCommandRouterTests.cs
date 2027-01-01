// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;
using Nx.Satellites.Runtime.Commands;

namespace Nx.Connector.Zalo.Tests.Commands;

[Collection(PostgresTestGroup.Name)]
[Trait("Category", "Integration")]
public sealed class ZaloCommandRouterTests : IDisposable
{
    private readonly PostgresFixture _db;
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloRuntimeController _runtimes = Substitute.For<IZaloRuntimeController>();
    private readonly RecordingAuditStore _audit = new();

    // The one clock of the processor and of the QR sessions it is given.
    private readonly FakeTimeProvider _time = new();
    private readonly ConnectorCommandPump _processor;

    public ZaloCommandRouterTests(PostgresFixture db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _ = _runtimes.StartAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(true);
        _processor = TestCommands.Pump(db.Accounts, db.Commands, Substitute.For<IChannelMessageStateStore>(), factory, _api, _protector, _runtimes, _time, NullLogger.Instance, NoHistory(db.Commands), audit: _audit);
    }

    private static ZaloHistoryCommandHandler NoHistory(IConnectorCommandStore commands)
        => new(commands, Substitute.For<IZaloSessionApi>(), null, new Nx.Connector.Zalo.Inbound.ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), false, TimeSpan.FromSeconds(30), new FakeTimeProvider(), NullLogger.Instance);

    public void Dispose()
    {
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task ProcessOrganization_ClaimsAndExpiresThroughOneStoreCall()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        IConnectorCommandStore store = Substitute.For<IConnectorCommandStore>();
        _ = store.ClaimConnectorCommandsAsync(organization, ChannelKind.ZaloPersonal, 10, TimeSpan.FromSeconds(60), Arg.Any<CancellationToken>())
            .Returns(new ConnectorCommandClaim([], 2));
        ConnectorCommandPump processor = TestCommands.Pump(
            _db.Accounts, store, Substitute.For<IChannelMessageStateStore>(), Substitute.For<IZaloClientFactory>(), _api, _protector, _runtimes, _time, NullLogger.Instance, NoHistory(store), audit: _audit);

        await processor.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        _ = store.Received(1).ClaimConnectorCommandsAsync(organization, ChannelKind.ZaloPersonal, 10, TimeSpan.FromSeconds(60), Arg.Any<CancellationToken>());
        _ = Assert.Single(store.ReceivedCalls());
    }

    [Fact]
    public async Task QrLogin_CreatesEncryptedAccount_AndTerminalResultHasNoQrImage()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-new");

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        using (JsonDocument result = JsonDocument.Parse(command.PayloadJson))
        {
            Assert.Equal("connected", result.RootElement.GetProperty("status").GetString());
            Assert.False(result.RootElement.TryGetProperty("qrImageBase64", out _));
        }

        Assert.DoesNotContain("QR-IMAGE-SENTINEL", command.PayloadJson, StringComparison.Ordinal);

        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        Assert.Equal("uid-new", account.ExternalAccountUid);
        Assert.Equal("Cửa hàng", account.DisplayName);
        Assert.Equal(ChannelAccountState.Connecting, account.State);

        byte[]? blob = await _db.Accounts.GetSessionMaterialAsync(organization, account.Id).ConfigureAwait(true);
        Assert.NotNull(blob);
        Assert.DoesNotContain(TestData.CookieSentinel, Encoding.Latin1.GetString(blob), StringComparison.Ordinal);
        Assert.Equal("uid-new", _protector.Unprotect(organization, account.Id, blob).Uid);

        Assert.Contains((organization, account.Id), await _db.Registry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal).ConfigureAwait(true));
        _ = _runtimes.Received(1).StartAsync(organization, account.Id, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Relogin_TargetedSameUid_RestoresTheSameAccountRow_AndStartsWithBackfill()
    {
        (OrganizationId organization, ChannelAccountRecord account, Guid conversationId) = await this.SeedLoggedOutAccountWithConversationAsync("uid-same", ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-same");

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, account.Id).ConfigureAwait(true);

        await this.AssertAccountRestoredAsync(organization, account.Id, conversationId, "uid-same", command).ConfigureAwait(true);
    }

    [Fact]
    public async Task QrLogin_UntargetedScanOfExistingUid_ReusesThatAccountRow()
    {
        (OrganizationId organization, ChannelAccountRecord account, Guid conversationId) = await this.SeedLoggedOutAccountWithConversationAsync("uid-scan", ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-scan");

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);

        Assert.DoesNotContain("internal_error", command.PayloadJson, StringComparison.Ordinal);
        await this.AssertAccountRestoredAsync(organization, account.Id, conversationId, "uid-scan", command).ConfigureAwait(true);
    }

    [Fact]
    public async Task Relogin_WithDifferentUid_IsAccountMismatch_AndChangesNothing()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-original");
        _ = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);
        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        byte[] before = (await _db.Accounts.GetSessionMaterialAsync(organization, account.Id).ConfigureAwait(true))!;
        _runtimes.ClearReceivedCalls();

        this.FakeSuccessfulScan("uid-someone-else");
        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, account.Id).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        using (JsonDocument result = JsonDocument.Parse(command.PayloadJson))
        {
            Assert.Equal("account_mismatch", result.RootElement.GetProperty("status").GetString());
            Assert.Equal("uid_mismatch", result.RootElement.GetProperty("reason").GetString());
        }

        Assert.DoesNotContain("qrImageBase64", command.PayloadJson, StringComparison.Ordinal);
        byte[] after = (await _db.Accounts.GetSessionMaterialAsync(organization, account.Id).ConfigureAwait(true))!;
        Assert.Equal(before, after);
        ChannelAccountRecord unchanged = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        Assert.Equal("uid-original", unchanged.ExternalAccountUid);
        Assert.Equal(account.State, unchanged.State);
        _ = _runtimes.DidNotReceiveWithAnyArgs().StartAsync(default, default, default, default);
    }

    [Fact]
    public async Task QrLogin_UidThatExistsOnlyInAnotherOrganization_CreatesANewAccountHere()
    {
        OrganizationId organizationA = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        OrganizationId organizationB = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        Guid accountA = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(organizationA, accountA, ChannelAccountState.NeedsRelogin, "uid-shared")).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-shared");

        _ = await this.RunCommandAsync(organizationB, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);

        ChannelAccountRecord created = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organizationB).ConfigureAwait(true));
        Assert.NotEqual(accountA, created.Id);
        Assert.Equal("uid-shared", created.ExternalAccountUid);
        ChannelAccountRecord untouched = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organizationA).ConfigureAwait(true));
        Assert.Equal(accountA, untouched.Id);
        Assert.Equal(ChannelAccountState.NeedsRelogin, untouched.State);
    }

    [Fact]
    public async Task Relogin_OfDisabledAccount_SetsConnectingAndStarts()
    {
        (OrganizationId organization, ChannelAccountRecord account, _) = await this.SeedLoggedOutAccountWithConversationAsync("uid-off", ChannelAccountState.Disabled).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-off");

        _ = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, account.Id).ConfigureAwait(true);

        ChannelAccountRecord restored = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        Assert.Equal(ChannelAccountState.Connecting, restored.State);
        _ = _runtimes.Received(1).StartAsync(organization, account.Id, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExpiredQr_EndsExpired_WithoutQrImage()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(Guid.NewGuid(), "QR-IMAGE-SENTINEL", "code", _time.GetUtcNow().AddSeconds(100)));
        _ = _client.PollQrStatusAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloLoginState(Guid.NewGuid(), ZaloLoginStatus.Expired, null, null, null));

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Expired, command.State);
        Assert.DoesNotContain("qrImageBase64", command.PayloadJson, StringComparison.Ordinal);
        Assert.Empty(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Disconnect_OfAnotherOrganizationsAccount_FailsAndStopsNothing()
    {
        OrganizationId organizationA = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        OrganizationId organizationB = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        Guid accountA = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(organizationA, accountA)).ConfigureAwait(true);

        ConnectorCommandRecord command = await this.RunCommandAsync(organizationB, ConnectorCommandKind.DisconnectAccount, accountA).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        Assert.Contains("account_not_found", command.PayloadJson, StringComparison.Ordinal);
        _ = _runtimes.DidNotReceiveWithAnyArgs().StopAsync(default, default);
        ChannelAccountRecord? untouched = await _db.Accounts.GetChannelAccountAsync(organizationA, accountA).ConfigureAwait(true);
        Assert.Equal(ChannelAccountState.Active, untouched!.State);
    }

    [Fact]
    public async Task QrLogin_WhenListenerCannotStart_ReportsFailedNotConnected()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-leased-elsewhere");
        _ = _runtimes.StartAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(false);

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Failed, command.State);
        Assert.Contains("listener_unavailable", command.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("qrImageBase64", command.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disconnect_WritesOneDisconnectedAuditWithActorAndAccount()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        Guid accountId = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(organization, accountId)).ConfigureAwait(true);

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.DisconnectAccount, accountId).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        RecordedEvent audit = Assert.Single(_audit.Events);
        Assert.Equal(organization, audit.Organization);
        Assert.Equal(command.RequestedByMemberId, audit.Actor);
        Assert.Equal(AuditAction.ChannelAccountDisconnected, audit.Action);
        Assert.Equal(accountId, audit.AccountId);
    }

    [Fact]
    public async Task QrLogin_NewUid_WritesOneConnectedAudit()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-new");

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);

        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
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
        (OrganizationId organization, ChannelAccountRecord account, _) = await this.SeedLoggedOutAccountWithConversationAsync("uid-audit-re", ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-re");

        _ = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, targeted ? account.Id : null).ConfigureAwait(true);

        RecordedEvent audit = Assert.Single(_audit.Events);
        Assert.Equal(AuditAction.ChannelAccountRelogin, audit.Action);
        Assert.Equal(account.Id, audit.AccountId);
        this.AssertDetailIsIdsOnly(audit, "uid-audit-re", account.DisplayName);
    }

    [Fact]
    public async Task RefusedCommands_WriteNoAudit()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-orig");
        _ = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);
        ChannelAccountRecord account = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        _audit.Events.Clear();

        this.FakeSuccessfulScan("uid-audit-other");
        _ = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, account.Id).ConfigureAwait(true);
        _ = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, Guid.CreateVersion7()).ConfigureAwait(true);
        _ = await this.RunCommandAsync(organization, ConnectorCommandKind.DisconnectAccount, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Empty(_audit.Events);
    }

    [Fact]
    public async Task ThrowingAuditStore_DoesNotChangeTheCommandResult()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(true);
        this.FakeSuccessfulScan("uid-audit-throw");
        _audit.Throw = true;

        ConnectorCommandRecord command = await this.RunCommandAsync(organization, ConnectorCommandKind.BeginLogin, null).ConfigureAwait(true);

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        _ = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        _ = _runtimes.Received(1).StartAsync(organization, Arg.Any<Guid>(), false, Arg.Any<CancellationToken>());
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

    private async Task<(OrganizationId Organization, ChannelAccountRecord Account, Guid ConversationId)> SeedLoggedOutAccountWithConversationAsync(string uid, ChannelAccountState state)
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(false);
        ChannelAccountRecord account = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(organization, Guid.CreateVersion7(), state, uid)).ConfigureAwait(false);
        ApplyInboundResult inbound = await _db.InboundMessages.ApplyInboundMessageAsync(
            organization,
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
        await _db.Accounts.SaveSessionMaterialAsync(organization, account.Id, _protector.Protect(organization, account.Id, TestData.Material(uid)), uid, account.DisplayName).ConfigureAwait(false);
        await _db.Accounts.SetChannelAccountStateAsync(organization, account.Id, state, "session_expired").ConfigureAwait(false);
        return (organization, account, inbound.ConversationId);
    }

    private async Task AssertAccountRestoredAsync(OrganizationId organization, Guid accountId, Guid conversationId, string uid, ConnectorCommandRecord command)
    {
        ChannelAccountRecord restored = Assert.Single(await _db.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(false));
        Assert.Equal(accountId, restored.Id);
        Assert.Equal(uid, restored.ExternalAccountUid);
        Assert.Equal(ChannelAccountState.Connecting, restored.State);
        ConversationRecord? conversation = await _db.Conversations.GetConversationAsync(organization, conversationId).ConfigureAwait(false);
        Assert.NotNull(conversation);
        Assert.Equal(accountId, conversation.ChannelAccountId);
        long rows = await _db.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_account WHERE organization_id = '{organization.Value}' AND external_account_uid = '{uid}';").ConfigureAwait(false);
        Assert.Equal(1L, rows);
        _ = _runtimes.Received(1).StartAsync(organization, accountId, true, Arg.Any<CancellationToken>());

        Assert.Equal(ConnectorCommandState.Succeeded, command.State);
        using JsonDocument result = JsonDocument.Parse(command.PayloadJson);
        Assert.Equal("connected", result.RootElement.GetProperty("status").GetString());
        Assert.Equal(accountId, result.RootElement.GetProperty("channelAccountId").GetGuid());
    }

    private void FakeSuccessfulScan(string uid)
    {
        Guid qrSession = Guid.NewGuid();
        ZaloSessionMaterial material = TestData.Material(uid);
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(qrSession, "QR-IMAGE-SENTINEL", "code", _time.GetUtcNow().AddSeconds(100)));
        _ = _client.PollQrStatusAsync(qrSession, Arg.Any<CancellationToken>())
            .Returns(new ZaloLoginState(qrSession, ZaloLoginStatus.Connected, "Cửa hàng", null, null));
        _ = _client.ConsumePendingMaterial(qrSession).Returns(material);
        _ = _api.LoginWithSessionAsync(material, Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(material));
    }

    private async Task<ConnectorCommandRecord> RunCommandAsync(OrganizationId organization, ConnectorCommandKind kind, Guid? accountId)
    {
        ConnectorCommandRecord created = await _db.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = accountId,
            Kind = kind,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = MemberId.NewVersion7(),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        }).ConfigureAwait(false);

        await _processor.ProcessOrganizationAsync(organization, default).ConfigureAwait(false);
        await _processor.WhenIdleAsync().ConfigureAwait(false);
        return (await _db.Commands.GetConnectorCommandAsync(organization, created.Id).ConfigureAwait(false))!;
    }
}
