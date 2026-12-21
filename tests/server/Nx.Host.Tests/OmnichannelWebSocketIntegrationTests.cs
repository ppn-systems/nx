// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Application.Identity;
using Nx.Application.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Xunit;
using WireOmni = Nx.Contracts.Omnichannel;

namespace Nx.Host.Tests;

/// <summary>
/// PostgreSQL-backed tests for the omnichannel host pipeline (inbound worker and event relay) that feeds the
/// realtime notifier. The real WebSocket handler tests live in <see cref="OmnichannelHandlersWebSocketTests"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelWebSocketIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_sweepInterval = TimeSpan.FromMinutes(30);

    private readonly PostgresTestDatabase _postgres = new();

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private string _adminConnectionString = string.Empty;
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private OmnichannelStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _adminConnectionString = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(_adminConnectionString);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);

        NpgsqlConnectionStringBuilder runtimeBuilder = new(_adminConnectionString)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = OmnichannelComposition.CreateStores(_runtimeDataSource);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData("pending", ZaloQrLoginStatus.Pending)]
    [InlineData("SCANNED", ZaloQrLoginStatus.Scanned)]
    [InlineData("connected", ZaloQrLoginStatus.Connected)]
    [InlineData("expired", ZaloQrLoginStatus.Expired)]
    [InlineData("declined", ZaloQrLoginStatus.Declined)]
    [InlineData("failed", ZaloQrLoginStatus.Failed)]
    [InlineData("notfound", ZaloQrLoginStatus.NotFound)]
    [InlineData("cancelled", ZaloQrLoginStatus.Cancelled)]
    public void EventRelay_MapStatus_MapsConnectorStatusStrings(string status, ZaloQrLoginStatus expected)
        => Assert.Equal(expected, OmnichannelEventRelay.MapStatus(status));

    [Fact]
    public void EventRelay_MapStatus_UnknownOrMissing_IsNull()
    {
        Assert.Null(OmnichannelEventRelay.MapStatus(null));
        Assert.Null(OmnichannelEventRelay.MapStatus("reconnecting"));
    }

    [Fact]
    public async Task InboundWorker_InboundEvent_BecomesOneMessageAndOnePublishedEvent()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("inbound-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:1", Payload("m1", "Xin chào", "chat.text")).ConfigureAwait(true));

        int created = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, created);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        (OrganizationId publishedOrganization, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal(organization, publishedOrganization);
        Assert.Equal("Xin chào", message.Body);
        Assert.Equal(MessageDirection.Inbound, message.Direction);
        (_, ConversationSummary conversation) = Assert.Single(_realtime.Conversations);
        Assert.Equal(message.ConversationId, conversation.Conversation.Id);
        Assert.Equal("Khách Hàng", conversation.ContactDisplayName);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_ReplayedProviderMessage_CreatesNothingAndPublishesNothing()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("replay-w").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:1", Payload("m1", "một lần", "chat.text")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        // A second event row for the same provider message (for example a history backfill under a different key).
        _ = await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "history:m1", Payload("m1", "một lần", "chat.text")).ConfigureAwait(true);
        int created = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        _ = Assert.Single(_realtime.Messages);
        _ = Assert.Single(_realtime.Conversations);
        Assert.Equal(2, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_UnknownPayloadVersion_IsMarkedFailedWithoutAMessage()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("version-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        string payload = JsonSerializer.Serialize(
            new ZaloInboundPayload(99, "thread", "uid", "Khách", "m1", "c1", "chat.text", 0, false, "hi", []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:v99", payload).ConfigureAwait(true);

        int created = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(
            "unsupported_payload_version",
            await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task InboundWorker_V3PayloadWithoutAKnownKind_IsMarkedFailedWithItsOwnReason()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("kind-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        string payload = JsonSerializer.Serialize(
            new ZaloInboundPayload(3, "thread", "uid", "Khách", "m1", "c1", "chat.text", 0, false, "hi", []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:v3-nokind", payload).ConfigureAwait(true);

        int created = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(
            "invalid_payload_kind",
            await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task InboundWorker_CustomerRecall_MarksTheTargetMessageRecalledByProviderId()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("recall-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:r1", Payload("r1", "xin chào", "chat.text")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        _ = await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "recall:r1", ActionPayload(ZaloInboundPayload.KindRecall, "r1", 0)).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}' AND recalled_at IS NOT NULL;").ConfigureAwait(true));
        Assert.Equal(2, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_CustomerReaction_SetsTheCustomerReactionOnTheTargetMessage()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("react-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:x1", Payload("x1", "xin chào", "chat.text")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        _ = await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "react:x1", ActionPayload(ZaloInboundPayload.KindReaction, "x1", (int)Reaction.Heart)).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal((short)Reaction.Heart, await this.ScalarAsync<short>($"SELECT customer_reaction FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(2, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_RecallOfAnotherOrganizationsMessage_ChangesNothing()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("recall-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("recall-iso-b").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organizationA, accountA, "msg:s1", Payload("s1", "của A", "chat.text")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await _stores.InboundEvents.TryEnqueueInboundEventAsync(organizationB, accountB, "recall:s1", ActionPayload(ZaloInboundPayload.KindRecall, "s1", 0)).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organizationB, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE recalled_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_NonTextPayload_UsesTypePlaceholderBody()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("placeholder-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:photo", Payload("p1", null, "chat.photo")).ConfigureAwait(true);

        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal("[chat.photo]", message.Body);
    }

    [Fact]
    public async Task InboundWorker_OrganizationSweep_NeverPublishesAnotherOrganizationsEvents()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("iso-wa").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("iso-wb").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organizationA, accountA, "msg:a", Payload("ma", "của A", "chat.text")).ConfigureAwait(true);
        _ = await _stores.InboundEvents.TryEnqueueInboundEventAsync(organizationB, accountB, "msg:b", Payload("mb", "của B", "chat.text")).ConfigureAwait(true);

        int createdA = await worker.ProcessOrganizationAsync(organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, createdA);
        (OrganizationId publishedOrganization, ChannelMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Equal(organizationA, publishedOrganization);
        Assert.Equal("của A", published.Body);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organizationB.Value}';").ConfigureAwait(true));

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, _realtime.Messages.Count);
        Assert.Equal(organizationB, _realtime.Messages[1].OrganizationId);
    }

    [Fact]
    public async Task InboundWorker_Run_ProcessesEventOnNotification()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("run-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = new(
            _stores!.Registry,
            _stores.InboundEvents,
            _stores.InboundMessages,
            _stores.Media,
            _stores.Conversations,
            _stores.Messages,
            _stores.MessageStates,
            new PostgresNotificationListener(_adminConnectionString),
            _realtime,
            TimeProvider.System,
            s_sweepInterval,
            NullLogger.Instance);
        using CancellationTokenSource stop = new();
        Task running = worker.RunAsync(stop.Token);

        _ = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:live", Payload("live-1", "đến ngay", "chat.text")).ConfigureAwait(true);
        bool delivered = await _realtime.WaitForAsync(static r => r.Messages.Count == 1, TimeSpan.FromSeconds(20)).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        await running.ConfigureAwait(true);
        Assert.True(delivered);
        Assert.Equal("đến ngay", _realtime.Messages[0].Message.Body);
    }

    [Fact]
    public async Task EventRelay_QrLoginResults_GoOnlyToTheRequestingMember_AndQrOnlyWhilePending()
    {
        (OrganizationId organization, _) = await this.SeedAccountAsync("qr-a").ConfigureAwait(true);
        OmnichannelEventRelay relay = this.CreateRelay();
        MemberId admin = MemberId.NewVersion7();
        Guid loginId = Guid.CreateVersion7();
        _ = await _stores!.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = organization,
            Id = loginId,
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = admin,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3),
        }).ConfigureAwait(true);
        _ = await _stores.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.CancelLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = admin,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3),
        }).ConfigureAwait(true);

        await _stores.Commands.UpdateConnectorCommandAsync(
            organization,
            loginId,
            ConnectorCommandState.Running,
            Result(new ConnectorCommandResultPayload("pending", "QRBASE64", 1_800_000_000_000, null, null, null))).ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{organization.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

        (OrganizationId qrOrganization, MemberId requester, ZaloQrLoginUpdate pending) = Assert.Single(_realtime.QrUpdates);
        Assert.Equal(organization, qrOrganization);
        Assert.Equal(admin, requester);
        Assert.Equal(loginId, pending.LoginId);
        Assert.Equal(ZaloQrLoginStatus.Pending, pending.Progress);
        Assert.Equal("QRBASE64", pending.QrImagePngBase64);
        Assert.Equal(1_800_000_000_000, pending.ExpiresAtUnixMs);

        Guid connectedAccount = Guid.CreateVersion7();
        await _stores.Commands.UpdateConnectorCommandAsync(
            organization,
            loginId,
            ConnectorCommandState.Succeeded,
            Result(new ConnectorCommandResultPayload("connected", null, 0, connectedAccount, "Zalo CSKH", null))).ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{organization.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, _realtime.QrUpdates.Count);
        ZaloQrLoginUpdate connected = _realtime.QrUpdates[1].Update;
        Assert.Equal(ZaloQrLoginStatus.Connected, connected.Progress);
        Assert.Equal(string.Empty, connected.QrImagePngBase64);
        Assert.Equal(connectedAccount, connected.ChannelAccountId);
        Assert.Equal("Zalo CSKH", connected.DisplayName);
        Assert.All(_realtime.QrUpdates, update => Assert.Equal(admin, update.RequestedBy));

        // Cancel/disconnect/reconnect commands are never relayed as QR login updates.
        Guid cancelId = _stores is null ? Guid.Empty : (await this.CommandIdAsync(organization, ConnectorCommandKind.CancelLogin).ConfigureAwait(true));
        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{organization.Value}:{cancelId}", CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(2, _realtime.QrUpdates.Count);
    }

    [Fact]
    public async Task EventRelay_QrLoginOfOtherOrganization_IsIgnored()
    {
        (OrganizationId organizationA, _) = await this.SeedAccountAsync("qr-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("qr-iso-b").ConfigureAwait(true);
        OmnichannelEventRelay relay = this.CreateRelay();
        Guid loginId = Guid.CreateVersion7();
        _ = await _stores!.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = organizationA,
            Id = loginId,
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            ResultJson = Result(new ConnectorCommandResultPayload("pending", "QR", 1, null, null, null)),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3),
        }).ConfigureAwait(true);

        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{organizationB.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_realtime.QrUpdates);
    }

    [Fact]
    public async Task EventRelay_AccountMismatchResult_IsRelayedAsAccountMismatch_ToTheRequesterOnly()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("qr-mismatch").ConfigureAwait(true);
        OmnichannelEventRelay relay = this.CreateRelay();
        MemberId admin = MemberId.NewVersion7();
        Guid loginId = Guid.CreateVersion7();
        _ = await _stores!.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = organization,
            Id = loginId,
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = account,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = admin,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3),
        }).ConfigureAwait(true);

        await _stores.Commands.UpdateConnectorCommandAsync(
            organization,
            loginId,
            ConnectorCommandState.Failed,
            "{\"status\":\"account_mismatch\",\"reason\":\"uid_mismatch\"}").ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{organization.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

        (OrganizationId updateOrganization, MemberId requester, ZaloQrLoginUpdate update) = Assert.Single(_realtime.QrUpdates);
        Assert.Equal(organization, updateOrganization);
        Assert.Equal(admin, requester);
        Assert.Equal(ZaloQrLoginStatus.AccountMismatch, update.Progress);
        Assert.Equal(string.Empty, update.QrImagePngBase64);
    }

    [Fact]
    public async Task EventRelay_AccountAndDeliveryChanges_ArePublishedToTheOrganization()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("relay-a").ConfigureAwait(true);
        OmnichannelEventRelay relay = this.CreateRelay();
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, InboundInput(account, "t", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, []).ConfigureAwait(true);

        await _stores.Accounts.SetChannelAccountStateAsync(organization, account, ChannelAccountState.Degraded, "listener_down").ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.AccountChannel, $"{organization.Value}:{account}", CancellationToken.None).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_message SET delivery_state = 2 WHERE organization_id = '{organization.Value}' AND id = '{reply!.Value.MessageId}';").ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.DeliveryChannel, $"{organization.Value}:{inbound.ConversationId}:{reply.Value.Seq}", CancellationToken.None).ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.DeliveryChannel, $"{organization.Value}:{inbound.ConversationId}:{inbound.Seq}", CancellationToken.None).ConfigureAwait(true);

        (OrganizationId accountOrganization, ChannelAccountRecord changed) = Assert.Single(_realtime.Accounts);
        Assert.Equal(organization, accountOrganization);
        Assert.Equal(ChannelAccountState.Degraded, changed.State);
        (_, ChannelMessageRecord delivered) = Assert.Single(_realtime.Messages);
        Assert.Equal(DeliveryState.Sent, delivered.DeliveryState);
        Assert.Equal(MessageDirection.Outbound, delivered.Direction);
    }

    [Fact]
    public async Task EventRelay_Run_RelaysRealNotificationsFromTheConnectorTables()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("relay-live").ConfigureAwait(true);
        OmnichannelEventRelay relay = new(_stores!.Accounts, _stores.Commands, _stores.Messages, new PostgresNotificationListener(_adminConnectionString), _realtime, _stores.Markers, NullLogger.Instance);
        using CancellationTokenSource stop = new();
        Task running = relay.RunAsync(stop.Token);

        // The listener registers asynchronously; keep nudging the account row until the relay has seen a notification.
        bool seen = false;
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(30));
        int round = 0;
        while (!seen && !deadline.IsCancellationRequested)
        {
            round++;
            await _stores!.Accounts.SetChannelAccountStateAsync(
                organization,
                account,
                round % 2 == 0 ? ChannelAccountState.Active : ChannelAccountState.Degraded,
                "round").ConfigureAwait(true);
            seen = await _realtime.WaitForAsync(static r => r.Accounts.Count > 0, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        }

        await stop.CancelAsync().ConfigureAwait(true);
        await running.ConfigureAwait(true);
        Assert.True(seen);
        Assert.All(_realtime.Accounts, static a => Assert.Equal("Zalo CSKH", a.Account.DisplayName));
    }

    private static string Payload(string messageId, string? text, string msgType)
        => JsonSerializer.Serialize(
            new ZaloInboundPayload(1, "thread-1", "uid-1", "Khách Hàng", messageId, "cli-" + messageId, msgType, 1_800_000_000_000, false, text, []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

    private static string ActionPayload(string kind, string targetMsgId, int reaction)
        => JsonSerializer.Serialize(
            new ZaloInboundPayload(3, "thread-1", "uid-1", "Khách Hàng", "act-" + targetMsgId + "-" + kind, "", "action", 1_800_000_001_000, false, null, [], kind, targetMsgId, reaction),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

    private static string Result(ConnectorCommandResultPayload payload)
        => JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.ConnectorCommandResultPayload);

    private static InboundMessageInput InboundInput(Guid account, string thread, string providerMessageId, string body)
        => new()
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = thread,
            DisplayName = "Khách Hàng",
            ProviderMessageId = providerMessageId,
            Body = body,
            SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
        };

    private OmnichannelInboundWorker CreateWorker()
        => new(
            _stores!.Registry,
            _stores.InboundEvents,
            _stores.InboundMessages,
            _stores.Media,
            _stores.Conversations,
            _stores.Messages,
            _stores.MessageStates,
            new IdleListener(),
            _realtime,
            _time,
            s_sweepInterval,
            NullLogger.Instance);

    private OmnichannelEventRelay CreateRelay()
        => new(_stores!.Accounts, _stores.Commands, _stores.Messages, new IdleListener(), _realtime, _stores.Markers, NullLogger.Instance);

    private async Task<Guid> CommandIdAsync(OrganizationId organization, ConnectorCommandKind kind)
        => await this.ScalarAsync<Guid>(
            $"SELECT id FROM omni_connector_command WHERE organization_id = '{organization.Value}' AND kind = {(short)kind} LIMIT 1;").ConfigureAwait(false);

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (organization, accountId);
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }

    private sealed class IdleListener : IPostgresNotificationListener
    {
        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onConnected,
            CancellationToken ct)
            => Task.Delay(Timeout.Infinite, ct);
    }
}

/// <summary>
/// End-to-end Nalix WebSocket tests for the omnichannel handlers and realtime pushes, backed by the in-memory
/// stores: allow/deny for every request opcode, requester-only QR delivery, and organization-scoped event fan-out.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed class OmnichannelHandlersWebSocketTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryOmnichannelStore _omniStore = new();

    private InMemoryConversationMarkerStore? _markers;

    private OmnichannelStores AllStores(InMemoryOmnichannelStore x)
        => new()
        {
            Registry = x,
            Accounts = x,
            Commands = x,
            InboundEvents = x,
            InboundMessages = x,
            Conversations = x,
            Messages = x,
            OutboundMessages = x,
            MessageActions = x,
            MessageStates = x,
            Media = x,
            Markers = _markers = new InMemoryConversationMarkerStore(x, x),
            GroupParticipants = new InMemoryGroupParticipantStore(x),
        };
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57350/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _owner1;
    private MemberId _owner2;
    private MemberId _agentA;
    private MemberId _plainMember;
    private MemberId _agentB;
    private Guid _accountId;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-omni-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _organizationA = OrganizationId.NewVersion7();
        _organizationB = OrganizationId.NewVersion7();
        _owner1 = MemberId.NewVersion7();
        _owner2 = MemberId.NewVersion7();
        _agentA = MemberId.NewVersion7();
        _plainMember = MemberId.NewVersion7();
        _agentB = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await this.SeedOrganizationAsync(_organizationA, "omni-a", now).ConfigureAwait(false);
        await this.SeedOrganizationAsync(_organizationB, "omni-b", now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _owner1, "owner1@omni-a.vn", "Owner 1", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _owner2, "owner2@omni-a.vn", "Owner 2", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _agentA, "agent@omni-a.vn", "Agent", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _plainMember, "plain@omni-a.vn", "Plain", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationB, _agentB, "agent@omni-b.vn", "Agent B", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug, now).ConfigureAwait(false);

        _accountId = Guid.CreateVersion7();
        _omniStore.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organizationA,
            Id = _accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _owner1,
        });

        ConnectionAuthThrottle authThrottle = new();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        InMemoryRoutingStore routing = new(_omniStore, _time);
        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
                TestPbkdf2Config.EnsureFastIterations();
                MemberPermissionResolver permissionResolver = new(_identityStore, _identityStore, _identityStore, realtime, _time);
                MemberAccountService members = new(_identityStore, _identityStore, _identityStore, _identityStore, realtime, _time);
                OrganizationRbacService rbac = new(_identityStore, _identityStore, permissionResolver, realtime, _time);
                IdentitySessionService service = new(
                    _identityStore,
                    _identityStore,
                    _identityStore,
                    authThrottle,
                    permissionResolver,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance);
                return new IdentityServices
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };
            },
            omnichannelFactory: notifier => OmnichannelComposition.CreateOmnichannelService(
                this.AllStores(_omniStore),
                _identityStore,
                notifier,
                _time,
                NullLogger<OmnichannelService>.Instance,
                new RoutingStores { Settings = routing, Availability = routing, AutoAssign = routing, Queue = routing }),
            omniAudienceResolver: new EveryoneAudienceResolver());

        await _runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races on Windows.
            }
        }
    }

    [Fact]
    public async Task QrLoginProgress_GoesOnlyToTheRequestingMembersConnections()
    {
        SocketSession owner1 = this.CreateClient();
        SocketSession owner2 = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner1, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(owner2, "omni-a", "owner2@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            TaskCompletionSource<ZaloQrLoginUpdatedEvent> ownerEvent = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ZaloQrLoginUpdatedEvent> otherAdminEvent = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ZaloQrLoginUpdatedEvent> agentEvent = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable s1 = owner1.Subscribe<ZaloQrLoginUpdatedEvent>(e => _ = ownerEvent.TrySetResult(Copy(e)));
            using IDisposable s2 = owner2.Subscribe<ZaloQrLoginUpdatedEvent>(e => _ = otherAdminEvent.TrySetResult(Copy(e)));
            using IDisposable s3 = agent.Subscribe<ZaloQrLoginUpdatedEvent>(e => _ = agentEvent.TrySetResult(Copy(e)));

            using StartZaloQrLoginReply started = await CallAsync<StartZaloQrLogin, StartZaloQrLoginReply>(owner1, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, started.Status);
            Guid loginId = started.LoginId;
            Assert.NotEqual(Guid.Empty, loginId);

            // The connector satellite reports progress through the command row; the host relay turns it into a push.
            await _omniStore.UpdateConnectorCommandAsync(
                _organizationA,
                loginId,
                ConnectorCommandState.Running,
                JsonSerializer.Serialize(
                    new Nx.Infrastructure.Omnichannel.ConnectorCommandResultPayload("pending", "QRBASE64", 1_800_000_000_000, null, null, null),
                    OmnichannelPayloadJsonContext.Default.ConnectorCommandResultPayload)).ConfigureAwait(true);
            OmnichannelEventRelay relay = new(_omniStore, _omniStore, _omniStore, new NoopListener(), (IOmnichannelRealtimeNotifier)_runtime!.RealtimePublisher, _markers!, NullLogger.Instance);
            await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{_organizationA.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

            ZaloQrLoginUpdatedEvent received = await ownerEvent.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(loginId, received.LoginId);
            Assert.Equal(ZaloQrLoginStatus.Pending, received.Status);
            Assert.Equal("QRBASE64", received.QrImagePngBase64);

            await Task.Delay(400).ConfigureAwait(true);
            Assert.False(otherAdminEvent.Task.IsCompleted, "another admin of the same organization must not receive the QR image");
            Assert.False(agentEvent.Task.IsCompleted, "an agent must not receive the QR image");
        }
        finally
        {
            await owner1.DisposeAsync().ConfigureAwait(true);
            await owner2.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task InboundMessage_IsPushedToConversationReadersOfThatOrganizationOnly()
    {
        SocketSession agent = this.CreateClient();
        SocketSession plain = this.CreateClient();
        SocketSession otherOrganizationAgent = this.CreateClient();
        try
        {
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(plain, "omni-a", "plain@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(otherOrganizationAgent, "omni-b", "agent@omni-b.vn").ConfigureAwait(true);

            TaskCompletionSource<ChannelMessageEvent> agentMessage = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ConversationChangedEvent> agentConversation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChannelMessageEvent> plainMessage = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChannelMessageEvent> otherOrganizationMessage = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable s1 = agent.Subscribe<ChannelMessageEvent>(e => _ = agentMessage.TrySetResult(Copy(e)));
            using IDisposable s2 = agent.Subscribe<ConversationChangedEvent>(e => _ = agentConversation.TrySetResult(Copy(e)));
            using IDisposable s3 = plain.Subscribe<ChannelMessageEvent>(e => _ = plainMessage.TrySetResult(Copy(e)));
            using IDisposable s4 = otherOrganizationAgent.Subscribe<ChannelMessageEvent>(e => _ = otherOrganizationMessage.TrySetResult(Copy(e)));

            string payload = JsonSerializer.Serialize(
                new Nx.Infrastructure.Omnichannel.ZaloInboundPayload(1, "thread-1", "uid-1", "Khách Hàng", "m1", "c1", "chat.text", 1_800_000_000_000, false, "Xin chào shop", []),
                OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
            Assert.True(await _omniStore.TryEnqueueInboundEventAsync(_organizationA, _accountId, "msg:1", payload).ConfigureAwait(true));
            using OmnichannelInboundWorker worker = new(
                _omniStore,
                _omniStore,
                _omniStore,
                _omniStore,
                _omniStore,
                _omniStore,
                _omniStore,
                new NoopListener(),
                (IOmnichannelRealtimeNotifier)_runtime!.RealtimePublisher,
                _time,
                TimeSpan.FromMinutes(30),
                NullLogger.Instance);
            Assert.Equal(1, await worker.ProcessOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true));

            ChannelMessageEvent message = await agentMessage.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal("Xin chào shop", message.Message.Body);
            Assert.Equal(MessageDirection.Inbound, message.Message.Direction);
            ConversationChangedEvent conversation = await agentConversation.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(message.Message.ConversationId, conversation.Conversation.ConversationId);
            Assert.Equal("Khách Hàng", conversation.Conversation.ContactDisplayName);
            Assert.Equal(1L, conversation.Conversation.LastSeq);
            // Group pushes never carry per-member read state, so they cannot reset an agent's unread count.
            Assert.Equal(0L, conversation.Conversation.LastReadSeq);
            Assert.Equal(0, conversation.Conversation.UnreadCount);

            await Task.Delay(400).ConfigureAwait(true);
            Assert.False(plainMessage.Task.IsCompleted, "a member without omnichannel.conversation.read must not receive inbox events");
            Assert.False(otherOrganizationMessage.Task.IsCompleted, "another organization must never receive the event");
        }
        finally
        {
            await agent.DisposeAsync().ConfigureAwait(true);
            await plain.DisposeAsync().ConfigureAwait(true);
            await otherOrganizationAgent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MessageActions_AllowedForTheAssignee_DeniedForOtherAgents_AndQuotedRepliesAreValidated()
    {
        ConversationRecord conversation = this.SeedConversation(_organizationA, _accountId);
        ConversationRecord other = this.SeedConversation(_organizationA, _accountId);
        ChannelMessageRecord inbound = this.SeedFull(conversation.Id, MessageDirection.Inbound, null, DeliveryState.None, true);
        ChannelMessageRecord sent = this.SeedFull(conversation.Id, MessageDirection.Outbound, _agentA.Value, DeliveryState.Sent, true);
        ChannelMessageRecord note = this.SeedFull(conversation.Id, MessageDirection.InternalNote, _agentA.Value, DeliveryState.None, false);
        ChannelMessageRecord recalled = this.SeedFull(conversation.Id, MessageDirection.Inbound, null, DeliveryState.None, true, recalled: true);
        ChannelMessageRecord foreign = this.SeedFull(other.Id, MessageDirection.Inbound, null, DeliveryState.None, true);

        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            // Not yet assigned: the agent holds the handle permission but is neither assignee nor assigner.
            using MutationResult unassignedReact = await CallAsync<ReactMessage, MutationResult>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.MessageId = inbound.Id;
                p.Reaction = Reaction.Heart;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, unassignedReact.Status);
            Assert.Equal(OmnichannelOpCode.ReactMessage, unassignedReact.RequestOpCode);

            using MutationResult assigned = await CallAsync<SetConversationAssignees, MutationResult>(owner, p =>
            {
                p.ConversationId = conversation.Id;
                p.AssigneeMemberIds = [_agentA.Value];
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, assigned.Status);

            using MutationResult react = await CallAsync<ReactMessage, MutationResult>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.MessageId = inbound.Id;
                p.Reaction = Reaction.Heart;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, react.Status);
            Assert.Equal(OmnichannelOpCode.ReactMessage, react.RequestOpCode);

            using MutationResult badReact = await CallAsync<ReactMessage, MutationResult>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.MessageId = inbound.Id;
                p.Reaction = Reaction.None;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, badReact.Status);

            using MutationResult unknownRecall = await CallAsync<RecallChannelMessage, MutationResult>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.MessageId = Guid.CreateVersion7();
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, unknownRecall.Status);
            Assert.Equal(OmnichannelOpCode.RecallChannelMessage, unknownRecall.RequestOpCode);

            // Quoted replies: a valid quote is accepted; notes, other conversations and recalled messages are refused.
            using SendChannelMessageReply quoted = await CallAsync<SendChannelMessage, SendChannelMessageReply>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.ClientMessageId = Guid.CreateVersion7();
                p.Body = "dạ vâng";
                p.QuotedMessageId = inbound.Id;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, quoted.Status);
            Assert.Equal(inbound.Id, (await _omniStore.GetMessageAsync(_organizationA, quoted.MessageId).ConfigureAwait(true))!.QuotedMessageId);

            foreach (ChannelMessageRecord target in new[] { note, foreign, recalled })
            {
                using SendChannelMessageReply refused = await CallAsync<SendChannelMessage, SendChannelMessageReply>(agent, p =>
                {
                    p.ConversationId = conversation.Id;
                    p.ClientMessageId = Guid.CreateVersion7();
                    p.Body = "dạ vâng";
                    p.QuotedMessageId = target.Id;
                }).ConfigureAwait(true);
                Assert.Equal(OpStatus.Invalid, refused.Status);
            }
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task EveryRequestOpcode_MemberWithoutOmnichannelPermissions_IsForbidden()
    {
        SocketSession plain = this.CreateClient();
        try
        {
            await SignInAsync(plain, "omni-a", "plain@omni-a.vn").ConfigureAwait(true);
            Guid id = Guid.CreateVersion7();

            await ExpectForbiddenAsync<StartZaloQrLogin>(plain, OmnichannelOpCode.StartZaloQrLogin, static _ => { }).ConfigureAwait(true);
            await ExpectForbiddenAsync<CancelZaloQrLogin>(plain, OmnichannelOpCode.CancelZaloQrLogin, p => p.LoginId = id).ConfigureAwait(true);
            await ExpectForbiddenAsync<ListChannelAccounts>(plain, OmnichannelOpCode.ListChannelAccounts, static _ => { }).ConfigureAwait(true);
            await ExpectForbiddenAsync<DisconnectChannelAccount>(plain, OmnichannelOpCode.DisconnectChannelAccount, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            await ExpectForbiddenAsync<ReconnectChannelAccount>(plain, OmnichannelOpCode.ReconnectChannelAccount, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            await ExpectForbiddenAsync<SyncConversations>(plain, OmnichannelOpCode.SyncConversations, p => p.Limit = 10).ConfigureAwait(true);
            await ExpectForbiddenAsync<SyncConversation>(plain, OmnichannelOpCode.SyncConversation, p => p.ConversationId = id).ConfigureAwait(true);
            await ExpectForbiddenAsync<SendChannelMessage>(plain, OmnichannelOpCode.SendChannelMessage, p =>
            {
                p.ConversationId = id;
                p.ClientMessageId = Guid.CreateVersion7();
                p.Body = "hi";
            }).ConfigureAwait(true);
            await ExpectForbiddenAsync<AddInternalNote>(plain, OmnichannelOpCode.AddInternalNote, p =>
            {
                p.ConversationId = id;
                p.ClientMessageId = Guid.CreateVersion7();
                p.Body = "note";
            }).ConfigureAwait(true);
            await ExpectForbiddenAsync<SetConversationAssignees>(plain, OmnichannelOpCode.SetConversationAssignees, p => p.ConversationId = id).ConfigureAwait(true);
            await ExpectForbiddenAsync<SetConversationMarker>(plain, OmnichannelOpCode.SetConversationMarker, p =>
            {
                p.ConversationId = id;
                p.Kind = ConversationMarkerKind.Pin;
                p.Enabled = true;
            }).ConfigureAwait(true);
            await ExpectForbiddenAsync<MarkConversationRead>(plain, OmnichannelOpCode.MarkConversationRead, p => p.ConversationId = id).ConfigureAwait(true);
            await ExpectForbiddenAsync<ReactMessage>(plain, OmnichannelOpCode.ReactMessage, p =>
            {
                p.ConversationId = id;
                p.MessageId = id;
                p.Reaction = Reaction.Heart;
            }).ConfigureAwait(true);
            await ExpectForbiddenAsync<RecallChannelMessage>(plain, OmnichannelOpCode.RecallChannelMessage, p =>
            {
                p.ConversationId = id;
                p.MessageId = id;
            }).ConfigureAwait(true);
        }
        finally
        {
            await plain.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AgentAndOwner_AllowedAndDeniedOperations_FollowTheirPermissions()
    {
        ConversationRecord conversation = this.SeedConversation(_organizationA, _accountId);
        _ = _omniStore.SeedInboundMessage(_organizationA, conversation.Id, "Xin chào", _time.GetUtcNow());
        _omniStore.SetAgentPhone(_organizationA, conversation.ContactId, "0912345678");

        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            // Agent: no account management, no assignment.
            using ListChannelAccountsReply agentAccounts = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(agent, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, agentAccounts.Status);
            Assert.False(agentAccounts.CallerCanManage);
            await ExpectForbiddenAsync<SetConversationAssignees>(agent, OmnichannelOpCode.SetConversationAssignees, p =>
            {
                p.ConversationId = conversation.Id;
                p.AssigneeMemberIds = [_agentA.Value];
            }).ConfigureAwait(true);

            // Owner: account list is secret-free wire data, assignment works.
            using ListChannelAccountsReply accounts = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(owner, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, accounts.Status);
            WireOmni.ChannelAccountWire account = Assert.Single(accounts.Accounts);
            Assert.Equal(_accountId, account.ChannelAccountId);
            Assert.Equal("Zalo CSKH", account.DisplayName);
            Assert.Equal(ChannelAccountState.Active, account.State);

            using MutationResult assigned = await CallAsync<SetConversationAssignees, MutationResult>(owner, p =>
            {
                p.ConversationId = conversation.Id;
                p.AssigneeMemberIds = [_agentA.Value];
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, assigned.Status);
            Assert.Equal(OmnichannelOpCode.SetConversationAssignees, assigned.RequestOpCode);

            // Agent: list, sync, reply as assignee, internal note, read and state.
            using SyncConversationsReply list = await CallAsync<SyncConversations, SyncConversationsReply>(agent, p => p.Limit = 20).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, list.Status);
            WireOmni.ConversationWire listed = Assert.Single(list.Conversations);
            Assert.Equal(conversation.Id, listed.ConversationId);
            Assert.Contains(_agentA.Value, listed.AssigneeMemberIds);

            using SyncConversationReply sync = await CallAsync<SyncConversation, SyncConversationReply>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.AfterSeq = 0;
                p.Limit = 50;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, sync.Status);
            Assert.Equal("Xin chào", Assert.Single(sync.Messages).Body);

            Guid clientId = Guid.CreateVersion7();
            using SendChannelMessageReply reply = await CallAsync<SendChannelMessage, SendChannelMessageReply>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.ClientMessageId = clientId;
                p.Body = "Dạ em chào anh";
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, reply.Status);
            Assert.Equal(2L, reply.Seq);

            using SendChannelMessageReply replayed = await CallAsync<SendChannelMessage, SendChannelMessageReply>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.ClientMessageId = clientId;
                p.Body = "Dạ em chào anh";
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, replayed.Status);
            Assert.Equal(reply.MessageId, replayed.MessageId);

            using SendChannelMessageReply note = await CallAsync<AddInternalNote, SendChannelMessageReply>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.ClientMessageId = Guid.CreateVersion7();
                p.Body = "khách quen";
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, note.Status);
            Assert.Equal(3L, note.Seq);

            using MutationResult read = await CallAsync<MarkConversationRead, MutationResult>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.UpToSeq = 3;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, read.Status);

            // Owner: account lifecycle commands.
            using MutationResult disconnect = await CallAsync<DisconnectChannelAccount, MutationResult>(owner, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, disconnect.Status);
            using MutationResult reconnect = await CallAsync<ReconnectChannelAccount, MutationResult>(owner, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, reconnect.Status);
            using MutationResult cancel = await CallAsync<CancelZaloQrLogin, MutationResult>(owner, p => p.LoginId = Guid.CreateVersion7()).ConfigureAwait(true);
            Assert.NotEqual(OpStatus.Forbidden, cancel.Status);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ChannelAccountStatusChanged_Agent_GetsStateWithoutReason_ManagerGetsTheReason()
    {
        this.SeedReloginAccount();
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            System.Collections.Concurrent.ConcurrentQueue<AccountSeen> agentEvents = new();
            TaskCompletionSource agentGotOne = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<AccountSeen> managerFull = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable s1 = agent.Subscribe<ChannelAccountStatusChangedEvent>(e =>
            {
                agentEvents.Enqueue(AccountSeen.From(e));
                _ = agentGotOne.TrySetResult();
            });
            using IDisposable s2 = owner.Subscribe<ChannelAccountStatusChangedEvent>(e =>
            {
                AccountSeen seen = AccountSeen.From(e);
                if (seen.StateReason.Length > 0)
                {
                    _ = managerFull.TrySetResult(seen);
                }
            });

            await _omniStore.SetChannelAccountStateAsync(_organizationA, _accountId, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);
            await this.RelayAccountChangeAsync().ConfigureAwait(true);

            AccountSeen full = await managerFull.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            await agentGotOne.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Assert.Equal("session_expired", full.StateReason);
            Assert.Equal(ChannelAccountState.NeedsRelogin, full.State);
            Assert.All(agentEvents, seen =>
            {
                Assert.Equal(ChannelAccountState.NeedsRelogin, seen.State);
                Assert.Equal(string.Empty, seen.StateReason);
                Assert.Equal(0L, seen.LastConnectedAtUnixMs);
            });
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ChannelAccountStatusChanged_AfterManagerLosesManage_TheReasonIsNoLongerDelivered()
    {
        this.SeedReloginAccount();
        SocketSession owner1 = this.CreateClient();
        SocketSession owner2 = this.CreateClient();
        try
        {
            await SignInAsync(owner1, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(owner2, "omni-a", "owner2@omni-a.vn").ConfigureAwait(true);

            TaskCompletionSource demoted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable permissions = owner2.Subscribe<Nx.Contracts.Identity.S2C.MemberPermissionsChangedEvent>(e => _ = e is not null && demoted.TrySetResult());
            Assert.Equal(OpStatus.Ok, await owner1.SetMemberRolesAsync(_owner2.Value, [RoleGrantWire.Permanent("omni-agent")]).ConfigureAwait(true));
            await demoted.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            System.Collections.Concurrent.ConcurrentQueue<AccountSeen> events = new();
            TaskCompletionSource got = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable s = owner2.Subscribe<ChannelAccountStatusChangedEvent>(e =>
            {
                events.Enqueue(AccountSeen.From(e));
                _ = got.TrySetResult();
            });

            await _omniStore.SetChannelAccountStateAsync(_organizationA, _accountId, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);
            await this.RelayAccountChangeAsync().ConfigureAwait(true);
            await got.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.All(events, seen => Assert.Equal(string.Empty, seen.StateReason));
            Assert.True(events.TryPeek(out AccountSeen? first));
            Assert.Equal(ChannelAccountState.NeedsRelogin, first.State);
        }
        finally
        {
            await owner1.DisposeAsync().ConfigureAwait(true);
            await owner2.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ChannelAccountStatusChanged_OtherOrganizationAndNonReaders_ReceiveNothing()
    {
        this.SeedReloginAccount();
        SocketSession plain = this.CreateClient();
        SocketSession otherOrganizationAgent = this.CreateClient();
        try
        {
            await SignInAsync(plain, "omni-a", "plain@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(otherOrganizationAgent, "omni-b", "agent@omni-b.vn").ConfigureAwait(true);

            int received = 0;
            using IDisposable s1 = plain.Subscribe<ChannelAccountStatusChangedEvent>(e => _ = e is not null ? Interlocked.Increment(ref received) : 0);
            using IDisposable s2 = otherOrganizationAgent.Subscribe<ChannelAccountStatusChangedEvent>(e => _ = e is not null ? Interlocked.Increment(ref received) : 0);

            await _omniStore.SetChannelAccountStateAsync(_organizationA, _accountId, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);
            await this.RelayAccountChangeAsync().ConfigureAwait(true);

            // A reply on each connection arrives after every push that was already written to it.
            await ExpectForbiddenAsync<ListChannelAccounts>(plain, OmnichannelOpCode.ListChannelAccounts, static _ => { }).ConfigureAwait(true);
            using ListChannelAccountsReply other = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(otherOrganizationAgent, static _ => { }).ConfigureAwait(true);
            Assert.Empty(other.Accounts);
            Assert.Equal(0, Volatile.Read(ref received));
        }
        finally
        {
            await plain.DisposeAsync().ConfigureAwait(true);
            await otherOrganizationAgent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ListChannelAccounts_Agent_IsOkAndRedacted_OwnerSeesReasonAndCanManage()
    {
        this.SeedReloginAccount();
        await _omniStore.SetChannelAccountStateAsync(_organizationA, _accountId, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            using ListChannelAccountsReply agentView = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(agent, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, agentView.Status);
            Assert.False(agentView.CallerCanManage);
            WireOmni.ChannelAccountWire redacted = Assert.Single(agentView.Accounts);
            Assert.Equal(ChannelAccountState.NeedsRelogin, redacted.State);
            Assert.Equal(string.Empty, redacted.StateReason);
            Assert.Equal(0L, redacted.LastConnectedAtUnixMs);

            using ListChannelAccountsReply ownerView = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(owner, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, ownerView.Status);
            Assert.True(ownerView.CallerCanManage);
            WireOmni.ChannelAccountWire full = Assert.Single(ownerView.Accounts);
            Assert.Equal("session_expired", full.StateReason);
            Assert.NotEqual(0L, full.LastConnectedAtUnixMs);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendReply_WhileAccountNeedsRelogin_IsUnavailable_AndInternalNoteIsOk()
    {
        this.SeedReloginAccount();
        await _omniStore.SetChannelAccountStateAsync(_organizationA, _accountId, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);
        ConversationRecord conversation = this.SeedConversation(_organizationA, _accountId) with { AssigneeMemberIds = [_agentA.Value] };
        _omniStore.SeedConversation(conversation, "Khách Hàng");
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            using SendChannelMessageReply reply = await CallAsync<SendChannelMessage, SendChannelMessageReply>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.ClientMessageId = Guid.CreateVersion7();
                p.Body = "Dạ em chào anh";
            }).ConfigureAwait(true);
            using SendChannelMessageReply note = await CallAsync<AddInternalNote, SendChannelMessageReply>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.ClientMessageId = Guid.CreateVersion7();
                p.Body = "khách quen";
            }).ConfigureAwait(true);

            Assert.Equal(OpStatus.Unavailable, reply.Status);
            Assert.Equal(OpStatus.Ok, note.Status);
        }
        finally
        {
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task StartZaloQrLogin_WithChannelAccountId_IsOk_AndForeignAccountIsNotFound()
    {
        this.SeedReloginAccount();
        Guid foreign = Guid.CreateVersion7();
        _omniStore.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organizationB,
            Id = foreign,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo B",
            State = ChannelAccountState.NeedsRelogin,
            CreatedByMemberId = _agentB,
        });
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            using StartZaloQrLoginReply targeted = await CallAsync<StartZaloQrLogin, StartZaloQrLoginReply>(owner, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            using StartZaloQrLoginReply notFound = await CallAsync<StartZaloQrLogin, StartZaloQrLoginReply>(owner, p => p.ChannelAccountId = foreign).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, targeted.Status);
            Assert.Equal(OpStatus.NotFound, notFound.Status);
            ConnectorCommandRecord command = Assert.Single(_omniStore.Commands);
            Assert.Equal(_accountId, command.ChannelAccountId);
            await ExpectForbiddenAsync<StartZaloQrLogin>(agent, OmnichannelOpCode.StartZaloQrLogin, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    private void SeedReloginAccount()
        => _omniStore.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organizationA,
            Id = _accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _owner1,
            LastConnectedAt = _time.GetUtcNow(),
        });

    private Task RelayAccountChangeAsync()
    {
        OmnichannelEventRelay relay = new(_omniStore, _omniStore, _omniStore, new NoopListener(), (IOmnichannelRealtimeNotifier)_runtime!.RealtimePublisher, _markers!, NullLogger.Instance);
        return relay.OnNotificationAsync(OmnichannelEventRelay.AccountChannel, $"{_organizationA.Value}:{_accountId}", CancellationToken.None);
    }

    private sealed record AccountSeen(ChannelAccountState State, string StateReason, long LastConnectedAtUnixMs, Guid ManagerMemberId = default)
    {
        public static AccountSeen From(ChannelAccountStatusChangedEvent e)
            => new(e.Account.State, e.Account.StateReason ?? string.Empty, e.Account.LastConnectedAtUnixMs, e.Account.ManagerMemberId);
    }

    [Fact]
    public async Task SetChannelAccountManager_Supervisor_ReturnsOkAndListShowsManager()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);

            using MutationResult set = await CallAsync<SetChannelAccountManager, MutationResult>(owner, p =>
            {
                p.ChannelAccountId = _accountId;
                p.ManagerMemberId = _agentA.Value;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, set.Status);
            Assert.Equal(OmnichannelOpCode.SetChannelAccountManager, set.RequestOpCode);

            using ListChannelAccountsReply accounts = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(owner, static _ => { }).ConfigureAwait(true);
            Assert.Equal(_agentA.Value, Assert.Single(accounts.Accounts).ManagerMemberId);

            using MutationResult unknown = await CallAsync<SetChannelAccountManager, MutationResult>(owner, p =>
            {
                p.ChannelAccountId = Guid.CreateVersion7();
                p.ManagerMemberId = _agentA.Value;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, unknown.Status);

            using MutationResult foreign = await CallAsync<SetChannelAccountManager, MutationResult>(owner, p =>
            {
                p.ChannelAccountId = _accountId;
                p.ManagerMemberId = _agentB.Value;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, foreign.Status);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetChannelAccountManager_Agent_ReturnsForbiddenMutationResult()
    {
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            await ExpectForbiddenAsync<SetChannelAccountManager>(agent, OmnichannelOpCode.SetChannelAccountManager, p =>
            {
                p.ChannelAccountId = _accountId;
                p.ManagerMemberId = _agentA.Value;
            }).ConfigureAwait(true);

            Assert.Null((await _omniStore.GetChannelAccountAsync(_organizationA, _accountId).ConfigureAwait(true))!.ManagerMemberId);
        }
        finally
        {
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetChannelAccountManager_SessionOfAnotherOrganization_ReturnsNotFound()
    {
        MemberId ownerB = MemberId.NewVersion7();
        await this.SeedMemberAsync(_organizationB, ownerB, "owner@omni-b.vn", "Owner B", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, _time.GetUtcNow()).ConfigureAwait(true);
        SocketSession session = this.CreateClient();
        try
        {
            await SignInAsync(session, "omni-b", "owner@omni-b.vn").ConfigureAwait(true);

            using MutationResult result = await CallAsync<SetChannelAccountManager, MutationResult>(session, p =>
            {
                p.ChannelAccountId = _accountId;
                p.ManagerMemberId = ownerB.Value;
            }).ConfigureAwait(true);

            Assert.Equal(OpStatus.NotFound, result.Status);
            Assert.Null((await _omniStore.GetChannelAccountAsync(_organizationA, _accountId).ConfigureAwait(true))!.ManagerMemberId);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationAssignees_AccountManagerAgent_ReturnsOk()
    {
        ConversationRecord conversation = this.SeedConversation(_organizationA, _accountId);
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            await ExpectForbiddenAsync<SetConversationAssignees>(agent, OmnichannelOpCode.SetConversationAssignees, p =>
            {
                p.ConversationId = conversation.Id;
                p.AssigneeMemberIds = [_plainMember.Value];
            }).ConfigureAwait(true);

            using MutationResult appointed = await CallAsync<SetChannelAccountManager, MutationResult>(owner, p =>
            {
                p.ChannelAccountId = _accountId;
                p.ManagerMemberId = _agentA.Value;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, appointed.Status);

            using MutationResult assigned = await CallAsync<SetConversationAssignees, MutationResult>(agent, p =>
            {
                p.ConversationId = conversation.Id;
                p.AssigneeMemberIds = [_owner2.Value];
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, assigned.Status);
            Assert.Equal(OmnichannelOpCode.SetConversationAssignees, assigned.RequestOpCode);
            ConversationRecord? stored = await _omniStore.GetConversationAsync(_organizationA, conversation.Id).ConfigureAwait(true);
            Assert.Equal([_owner2.Value], stored!.AssigneeMemberIds);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationAssignees_AccountManagerOfAnotherAccount_ReturnsForbidden()
    {
        Guid otherAccount = Guid.CreateVersion7();
        _omniStore.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organizationA,
            Id = otherAccount,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo khác",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _owner1,
        });
        ConversationRecord foreignConversation = this.SeedConversation(_organizationA, otherAccount);
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);
            using MutationResult appointed = await CallAsync<SetChannelAccountManager, MutationResult>(owner, p =>
            {
                p.ChannelAccountId = _accountId;
                p.ManagerMemberId = _agentA.Value;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, appointed.Status);

            await ExpectForbiddenAsync<SetConversationAssignees>(agent, OmnichannelOpCode.SetConversationAssignees, p =>
            {
                p.ConversationId = foreignConversation.Id;
                p.AssigneeMemberIds = [_owner2.Value];
            }).ConfigureAwait(true);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ChannelAccountStatusChangedEvent_AfterAppointment_ReachesReaderWithManagerIdAndEmptyReason()
    {
        this.SeedReloginAccount();
        SocketSession owner = this.CreateClient();
        SocketSession reader = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(reader, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);

            TaskCompletionSource<AccountSeen> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subscription = reader.Subscribe<ChannelAccountStatusChangedEvent>(e => _ = seen.TrySetResult(AccountSeen.From(e)));

            using MutationResult appointed = await CallAsync<SetChannelAccountManager, MutationResult>(owner, p =>
            {
                p.ChannelAccountId = _accountId;
                p.ManagerMemberId = _plainMember.Value;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, appointed.Status);
            await _omniStore.SetChannelAccountStateAsync(_organizationA, _accountId, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);
            await this.RelayAccountChangeAsync().ConfigureAwait(true);

            AccountSeen received = await seen.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Assert.Equal(_plainMember.Value, received.ManagerMemberId);
            Assert.Equal(string.Empty, received.StateReason);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await reader.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task CrossOrganization_ConversationIds_AreNotFound()
    {
        ConversationRecord conversationA = this.SeedConversation(_organizationA, _accountId);
        SocketSession agentB = this.CreateClient();
        try
        {
            await SignInAsync(agentB, "omni-b", "agent@omni-b.vn").ConfigureAwait(true);

            using SyncConversationReply sync = await CallAsync<SyncConversation, SyncConversationReply>(agentB, p =>
            {
                p.ConversationId = conversationA.Id;
                p.Limit = 10;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, sync.Status);
            Assert.Empty(sync.Messages);

            using SyncConversationsReply list = await CallAsync<SyncConversations, SyncConversationsReply>(agentB, p => p.Limit = 20).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, list.Status);
            Assert.Empty(list.Conversations);
        }
        finally
        {
            await agentB.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationMarker_AgentWithReadOnly_NotAccountManager_Forbidden_NothingRecorded()
    {
        ConversationRecord conversation = this.SeedMarkerConversation(_organizationA, ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, null);
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(agent, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);
            await ExpectForbiddenAsync<SetConversationMarker>(agent, OmnichannelOpCode.SetConversationMarker, p =>
            {
                p.ConversationId = conversation.Id;
                p.Kind = ConversationMarkerKind.Pin;
                p.Enabled = true;
            }).ConfigureAwait(true);

            Assert.Empty(_markers!.Pushes);
        }
        finally
        {
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationMarker_AccountManager_Pin_Ok_RecordsIntentAndEventReachesAudience()
    {
        ConversationRecord conversation = this.SeedMarkerConversation(_organizationA, ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, _agentA);
        SocketSession manager = this.CreateClient();
        SocketSession receiver = this.CreateClient();
        try
        {
            await SignInAsync(manager, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(receiver, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            TaskCompletionSource<MarkerSeen> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subscription = receiver.Subscribe<ConversationMarkerChangedEvent>(e => _ = seen.TrySetResult(MarkerSeen.From(e)));

            using MutationResult result = await CallAsync<SetConversationMarker, MutationResult>(manager, p =>
            {
                p.ConversationId = conversation.Id;
                p.Kind = ConversationMarkerKind.Pin;
                p.Enabled = true;
            }).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, result.Status);
            Assert.Equal(OmnichannelOpCode.SetConversationMarker, result.RequestOpCode);
            InMemoryConversationMarkerStore.MarkerPushRow push = Assert.Single(_markers!.Pushes);
            Assert.Equal(conversation.Id, push.ConversationId);
            Assert.Equal(ConversationMarkerKind.Pin, push.Kind);
            Assert.True(push.DesiredEnabled);
            MarkerSeen marker = await seen.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(conversation.Id, marker.ConversationId);
            Assert.True(marker.Pinned);
            Assert.Equal(0L, marker.MutedUntilUnixMs);
            Assert.False(marker.ManualUnread);
        }
        finally
        {
            await manager.DisposeAsync().ConfigureAwait(true);
            await receiver.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationMarker_Assigner_MuteForever_Ok_EventCarriesMinusOne()
    {
        ConversationRecord conversation = this.SeedMarkerConversation(_organizationA, ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, null);
        SocketSession owner = this.CreateClient();
        SocketSession receiver = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(receiver, "omni-a", "agent@omni-a.vn").ConfigureAwait(true);
            TaskCompletionSource<MarkerSeen> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subscription = receiver.Subscribe<ConversationMarkerChangedEvent>(e => _ = seen.TrySetResult(MarkerSeen.From(e)));

            using MutationResult result = await CallAsync<SetConversationMarker, MutationResult>(owner, p =>
            {
                p.ConversationId = conversation.Id;
                p.Kind = ConversationMarkerKind.Mute;
                p.Enabled = true;
                p.MuteUntilUnixMs = -1;
            }).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, result.Status);
            MarkerSeen marker = await seen.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(-1L, marker.MutedUntilUnixMs);
            Assert.False(marker.Pinned);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await receiver.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationMarker_FacebookAccountConversation_Invalid()
    {
        ConversationRecord conversation = this.SeedMarkerConversation(_organizationA, ChannelKind.FacebookPage, ChannelConversationKind.Direct, null);
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            using MutationResult result = await CallAsync<SetConversationMarker, MutationResult>(owner, p =>
            {
                p.ConversationId = conversation.Id;
                p.Kind = ConversationMarkerKind.Pin;
                p.Enabled = true;
            }).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, result.Status);
            Assert.Equal(OmnichannelOpCode.SetConversationMarker, result.RequestOpCode);
            Assert.Empty(_markers!.Pushes);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationMarker_GroupConversation_Accepted_OnZalo()
    {
        ConversationRecord conversation = this.SeedMarkerConversation(_organizationA, ChannelKind.ZaloPersonal, ChannelConversationKind.Group, null);
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            using MutationResult result = await CallAsync<SetConversationMarker, MutationResult>(owner, p =>
            {
                p.ConversationId = conversation.Id;
                p.Kind = ConversationMarkerKind.ManualUnread;
                p.Enabled = true;
            }).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, result.Status);
            Assert.Equal(ConversationMarkerKind.ManualUnread, Assert.Single(_markers!.Pushes).Kind);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationMarker_UndefinedKind_Invalid()
    {
        ConversationRecord conversation = this.SeedMarkerConversation(_organizationA, ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, null);
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            using MutationResult result = await CallAsync<SetConversationMarker, MutationResult>(owner, p =>
            {
                p.ConversationId = conversation.Id;
                p.Kind = (ConversationMarkerKind)99;
                p.Enabled = true;
            }).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, result.Status);
            Assert.Empty(_markers!.Pushes);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationMarker_OrganizationBConversationFromOrganizationACaller_NotFoundOrForbidden_AndNoEventToOrganizationB()
    {
        ConversationRecord foreign = this.SeedMarkerConversation(_organizationB, ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, null);
        SocketSession owner = this.CreateClient();
        SocketSession organizationBAgent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "omni-a", "owner1@omni-a.vn").ConfigureAwait(true);
            await SignInAsync(organizationBAgent, "omni-b", "agent@omni-b.vn").ConfigureAwait(true);
            TaskCompletionSource<MarkerSeen> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subscription = organizationBAgent.Subscribe<ConversationMarkerChangedEvent>(e => _ = seen.TrySetResult(MarkerSeen.From(e)));

            using MutationResult result = await CallAsync<SetConversationMarker, MutationResult>(owner, p =>
            {
                p.ConversationId = foreign.Id;
                p.Kind = ConversationMarkerKind.Pin;
                p.Enabled = true;
            }).ConfigureAwait(true);

            Assert.True(result.Status is OpStatus.NotFound or OpStatus.Forbidden, $"unexpected status {result.Status}");
            Assert.Equal(0, _markers!.CountPushes(_organizationB));
            Assert.Empty(_markers.Pushes);
            await Task.Delay(400).ConfigureAwait(true);
            Assert.False(seen.Task.IsCompleted, "another organization must never receive the event");
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await organizationBAgent.DisposeAsync().ConfigureAwait(true);
        }
    }

    private sealed record MarkerSeen(Guid ConversationId, bool Pinned, long MutedUntilUnixMs, bool ManualUnread)
    {
        public static MarkerSeen From(ConversationMarkerChangedEvent e)
            => new(e.ConversationId, e.Pinned, e.MutedUntilUnixMs, e.ManualUnread);
    }

    private ConversationRecord SeedMarkerConversation(OrganizationId organization, ChannelKind kind, ChannelConversationKind conversationKind, MemberId? manager)
    {
        Guid accountId = Guid.CreateVersion7();
        _omniStore.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = kind,
            DisplayName = "Marker account",
            ExternalAccountUid = "uid-" + accountId.ToString("N"),
            State = ChannelAccountState.Active,
            CreatedByMemberId = organization == _organizationA ? _owner1 : _agentB,
            ManagerMemberId = manager,
        });
        ConversationRecord conversation = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + Guid.NewGuid().ToString("N"),
            State = ConversationState.Open,
            Kind = conversationKind,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
            WaitingSince = _time.GetUtcNow(),
        };
        _omniStore.SeedConversation(conversation, "Khách Hàng");
        return conversation;
    }

    private ConversationRecord SeedConversation(OrganizationId organization, Guid accountId)
    {
        ConversationRecord conversation = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + Guid.NewGuid().ToString("N"),
            State = ConversationState.Open,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
            WaitingSince = _time.GetUtcNow(),
        };
        _omniStore.SeedConversation(conversation, "Khách Hàng");
        return conversation;
    }

    private ChannelMessageRecord SeedFull(
        Guid conversationId,
        MessageDirection direction,
        Guid? sender,
        DeliveryState state,
        bool providerIds,
        bool recalled = false)
    {
        string id = Guid.NewGuid().ToString("N");
        return _omniStore.SeedMessage(new ChannelMessageRecord
        {
            OrganizationId = _organizationA,
            ConversationId = conversationId,
            Id = Guid.CreateVersion7(),
            Direction = direction,
            SenderMemberId = sender,
            ClientMessageId = sender is null ? null : Guid.CreateVersion7(),
            Body = "nội dung",
            DeliveryState = state,
            CreatedAt = _time.GetUtcNow(),
            ProviderMessageId = providerIds ? "msg-" + id : null,
            ProviderCliMessageId = providerIds ? "cli-" + id : null,
            RecalledAt = recalled ? _time.GetUtcNow() : null,
        });
    }

    private static async Task<TReply> CallAsync<TRequest, TReply>(SocketSession session, Action<TRequest> populate)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
    {
        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);
        return await session.RequestAsync<TReply>(lease.Value).ConfigureAwait(false);
    }

    private static async Task ExpectForbiddenAsync<TRequest>(SocketSession session, ushort opCode, Action<TRequest> populate)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
    {
        using MutationResult result = await CallAsync<TRequest, MutationResult>(session, populate).ConfigureAwait(false);
        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Equal(opCode, result.RequestOpCode);
    }

    private static ZaloQrLoginUpdatedEvent Copy(ZaloQrLoginUpdatedEvent source)
        => new()
        {
            LoginId = source.LoginId,
            Status = source.Status,
            QrImagePngBase64 = source.QrImagePngBase64,
            ExpiresAtUnixMs = source.ExpiresAtUnixMs,
            ChannelAccountId = source.ChannelAccountId,
            DisplayName = source.DisplayName,
        };

    private static ChannelMessageEvent Copy(ChannelMessageEvent source)
        => new()
        {
            Message = new WireOmni.ChannelMessageWire
            {
                MessageId = source.Message.MessageId,
                ConversationId = source.Message.ConversationId,
                Seq = source.Message.Seq,
                Direction = source.Message.Direction,
                Body = source.Message.Body,
            },
        };

    private static ConversationChangedEvent Copy(ConversationChangedEvent source)
        => new()
        {
            Conversation = new WireOmni.ConversationWire
            {
                ConversationId = source.Conversation.ConversationId,
                ContactDisplayName = source.Conversation.ContactDisplayName,
                LastSeq = source.Conversation.LastSeq,
                LastReadSeq = source.Conversation.LastReadSeq,
                UnreadCount = source.Conversation.UnreadCount,
            },
        };

    private static async Task SignInAsync(SocketSession session, string organizationSlug, string email)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        SignInWithPasswordOutcome complete = await session.SignInWithPasswordAsync(
            organizationSlug,
            email,
            Password,
            Guid.NewGuid(),
            "OmniTestDevice").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, complete.Status);
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "omni-e2e",
        });

    private async Task SeedOrganizationAsync(OrganizationId organization, string slug, DateTimeOffset now)
    {
        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = "Organization " + slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        await _identityStore.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, now)).ConfigureAwait(false);
    }

    private async Task SeedMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string email,
        string displayName,
        OrganizationRole role,
        string roleSlug,
        DateTimeOffset now)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityStore.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
        RoleId roleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                roleId = roles[i].Id;
                break;
            }
        }

        await _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class NoopListener : IPostgresNotificationListener
    {
        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onCatchUp,
            CancellationToken ct)
            => Task.CompletedTask;
    }
}
