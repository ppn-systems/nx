// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>
/// PostgreSQL-backed tests for the omnichannel host pipeline (inbound worker and event relay) that feeds the
/// realtime notifier. The WebSocket handler tests join this fixture once the omnichannel handlers can be mapped.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelWebSocketIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_sweepInterval = TimeSpan.FromMinutes(30);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private string _adminConnectionString = string.Empty;
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelStore? _store;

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
        _store = new PostgresOmnichannelStore(_runtimeDataSource);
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
    [InlineData("pending", ZaloQrLoginProgress.Pending)]
    [InlineData("SCANNED", ZaloQrLoginProgress.Scanned)]
    [InlineData("connected", ZaloQrLoginProgress.Connected)]
    [InlineData("expired", ZaloQrLoginProgress.Expired)]
    [InlineData("declined", ZaloQrLoginProgress.Declined)]
    [InlineData("failed", ZaloQrLoginProgress.Failed)]
    [InlineData("notfound", ZaloQrLoginProgress.NotFound)]
    [InlineData("cancelled", ZaloQrLoginProgress.Cancelled)]
    public void EventRelay_MapStatus_MapsConnectorStatusStrings(string status, ZaloQrLoginProgress expected)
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
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("inbound-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        Assert.True(await _store!.TryEnqueueInboundEventAsync(org, account, "msg:1", Payload("m1", "Xin chào", "chat.text")).ConfigureAwait(true));

        int created = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, created);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        (OrganizationId publishedOrg, OmniMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal(org, publishedOrg);
        Assert.Equal("Xin chào", message.Body);
        Assert.Equal(OmniMessageDirection.Inbound, message.Direction);
        (_, OmniConversationSummary conversation) = Assert.Single(_realtime.Conversations);
        Assert.Equal(message.ConversationId, conversation.Conversation.Id);
        Assert.Equal("Khách Hàng", conversation.ContactDisplayName);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_ReplayedProviderMessage_CreatesNothingAndPublishesNothing()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("replay-w").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _store!.TryEnqueueInboundEventAsync(org, account, "msg:1", Payload("m1", "một lần", "chat.text")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

        // A second event row for the same provider message (for example a history backfill under a different key).
        _ = await _store.TryEnqueueInboundEventAsync(org, account, "history:m1", Payload("m1", "một lần", "chat.text")).ConfigureAwait(true);
        int created = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        _ = Assert.Single(_realtime.Messages);
        _ = Assert.Single(_realtime.Conversations);
        Assert.Equal(2, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_UnknownPayloadVersion_IsMarkedFailedWithoutAMessage()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("version-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        string payload = JsonSerializer.Serialize(
            new ZaloInboundPayload(2, "thread", "uid", "Khách", "m1", "c1", "chat.text", 0, false, "hi", []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        _ = await _store!.TryEnqueueInboundEventAsync(org, account, "msg:v2", payload).ConfigureAwait(true);

        int created = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(
            "unsupported_payload_version",
            await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task InboundWorker_NonTextPayload_UsesTypePlaceholderBody()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("placeholder-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _store!.TryEnqueueInboundEventAsync(org, account, "msg:photo", Payload("p1", null, "chat.photo")).ConfigureAwait(true);

        _ = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

        (_, OmniMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal("[chat.photo]", message.Body);
    }

    [Fact]
    public async Task InboundWorker_OrganizationSweep_NeverPublishesAnotherOrganizationsEvents()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("iso-wa").ConfigureAwait(true);
        (OrganizationId orgB, Guid accountB) = await this.SeedAccountAsync("iso-wb").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker();
        _ = await _store!.TryEnqueueInboundEventAsync(orgA, accountA, "msg:a", Payload("ma", "của A", "chat.text")).ConfigureAwait(true);
        _ = await _store.TryEnqueueInboundEventAsync(orgB, accountB, "msg:b", Payload("mb", "của B", "chat.text")).ConfigureAwait(true);

        int createdA = await worker.ProcessOrganizationAsync(orgA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, createdA);
        (OrganizationId publishedOrg, OmniMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Equal(orgA, publishedOrg);
        Assert.Equal("của A", published.Body);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{orgB.Value}';").ConfigureAwait(true));

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, _realtime.Messages.Count);
        Assert.Equal(orgB, _realtime.Messages[1].OrganizationId);
    }

    [Fact]
    public async Task InboundWorker_Run_ProcessesEventOnNotification()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("run-a").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = new(
            _store!,
            new PostgresNotificationListener(_adminConnectionString),
            _realtime,
            TimeProvider.System,
            s_sweepInterval,
            NullLogger.Instance);
        using CancellationTokenSource stop = new();
        Task running = worker.RunAsync(stop.Token);

        _ = await _store!.TryEnqueueInboundEventAsync(org, account, "msg:live", Payload("live-1", "đến ngay", "chat.text")).ConfigureAwait(true);
        bool delivered = await _realtime.WaitForAsync(static r => r.Messages.Count == 1, TimeSpan.FromSeconds(20)).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        await running.ConfigureAwait(true);
        Assert.True(delivered);
        Assert.Equal("đến ngay", _realtime.Messages[0].Message.Body);
    }

    [Fact]
    public async Task EventRelay_QrLoginResults_GoOnlyToTheRequestingMember_AndQrOnlyWhilePending()
    {
        (OrganizationId org, _) = await this.SeedAccountAsync("qr-a").ConfigureAwait(true);
        OmnichannelEventRelay relay = this.CreateRelay();
        MemberId admin = MemberId.NewVersion7();
        Guid loginId = Guid.CreateVersion7();
        _ = await _store!.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = org,
            Id = loginId,
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.StartQrLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = admin,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3),
        }).ConfigureAwait(true);
        _ = await _store.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = org,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.CancelQrLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = admin,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3),
        }).ConfigureAwait(true);

        await _store.UpdateConnectorCommandAsync(
            org,
            loginId,
            ConnectorCommandState.Running,
            Result(new ConnectorCommandResultPayload("pending", "QRBASE64", 1_800_000_000_000, null, null, null))).ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{org.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

        (OrganizationId qrOrg, MemberId requester, ZaloQrLoginUpdate pending) = Assert.Single(_realtime.QrUpdates);
        Assert.Equal(org, qrOrg);
        Assert.Equal(admin, requester);
        Assert.Equal(loginId, pending.LoginId);
        Assert.Equal(ZaloQrLoginProgress.Pending, pending.Progress);
        Assert.Equal("QRBASE64", pending.QrImagePngBase64);
        Assert.Equal(1_800_000_000_000, pending.ExpiresAtUnixMs);

        Guid connectedAccount = Guid.CreateVersion7();
        await _store.UpdateConnectorCommandAsync(
            org,
            loginId,
            ConnectorCommandState.Succeeded,
            Result(new ConnectorCommandResultPayload("connected", null, 0, connectedAccount, "Zalo CSKH", null))).ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{org.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, _realtime.QrUpdates.Count);
        ZaloQrLoginUpdate connected = _realtime.QrUpdates[1].Update;
        Assert.Equal(ZaloQrLoginProgress.Connected, connected.Progress);
        Assert.Equal(string.Empty, connected.QrImagePngBase64);
        Assert.Equal(connectedAccount, connected.ChannelAccountId);
        Assert.Equal("Zalo CSKH", connected.DisplayName);
        Assert.All(_realtime.QrUpdates, update => Assert.Equal(admin, update.RequestedBy));

        // Cancel/disconnect/reconnect commands are never relayed as QR login updates.
        Guid cancelId = _store is null ? Guid.Empty : (await this.CommandIdAsync(org, ConnectorCommandKind.CancelQrLogin).ConfigureAwait(true));
        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{org.Value}:{cancelId}", CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(2, _realtime.QrUpdates.Count);
    }

    [Fact]
    public async Task EventRelay_QrLoginOfOtherOrganization_IsIgnored()
    {
        (OrganizationId orgA, _) = await this.SeedAccountAsync("qr-iso-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("qr-iso-b").ConfigureAwait(true);
        OmnichannelEventRelay relay = this.CreateRelay();
        Guid loginId = Guid.CreateVersion7();
        _ = await _store!.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = orgA,
            Id = loginId,
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.StartQrLogin,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            ResultJson = Result(new ConnectorCommandResultPayload("pending", "QR", 1, null, null, null)),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3),
        }).ConfigureAwait(true);

        await relay.OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{orgB.Value}:{loginId}", CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_realtime.QrUpdates);
    }

    [Fact]
    public async Task EventRelay_AccountAndDeliveryChanges_ArePublishedToTheOrganization()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("relay-a").ConfigureAwait(true);
        OmnichannelEventRelay relay = this.CreateRelay();
        ApplyInboundResult inbound = await _store!.ApplyInboundMessageAsync(org, InboundInput(account, "t", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _store.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null).ConfigureAwait(true);

        await _store.SetChannelAccountStateAsync(org, account, ChannelAccountState.Degraded, "listener_down").ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.AccountChannel, $"{org.Value}:{account}", CancellationToken.None).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_message SET delivery_state = 2 WHERE organization_id = '{org.Value}' AND id = '{reply!.Value.MessageId}';").ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.DeliveryChannel, $"{org.Value}:{inbound.ConversationId}:{reply.Value.Seq}", CancellationToken.None).ConfigureAwait(true);
        await relay.OnNotificationAsync(OmnichannelEventRelay.DeliveryChannel, $"{org.Value}:{inbound.ConversationId}:{inbound.Seq}", CancellationToken.None).ConfigureAwait(true);

        (OrganizationId accountOrg, ChannelAccountRecord changed) = Assert.Single(_realtime.Accounts);
        Assert.Equal(org, accountOrg);
        Assert.Equal(ChannelAccountState.Degraded, changed.State);
        (_, OmniMessageRecord delivered) = Assert.Single(_realtime.Messages);
        Assert.Equal(OmniDeliveryState.Sent, delivered.DeliveryState);
        Assert.Equal(OmniMessageDirection.Outbound, delivered.Direction);
    }

    [Fact]
    public async Task EventRelay_Run_RelaysRealNotificationsFromTheConnectorTables()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("relay-live").ConfigureAwait(true);
        OmnichannelEventRelay relay = new(_store!, new PostgresNotificationListener(_adminConnectionString), _realtime, NullLogger.Instance);
        using CancellationTokenSource stop = new();
        Task running = relay.RunAsync(stop.Token);

        // The listener registers asynchronously; keep nudging the account row until the relay has seen a notification.
        bool seen = false;
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(30));
        int round = 0;
        while (!seen && !deadline.IsCancellationRequested)
        {
            round++;
            await _store!.SetChannelAccountStateAsync(
                org,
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
        => new(_store!, new IdleListener(), _realtime, _time, s_sweepInterval, NullLogger.Instance);

    private OmnichannelEventRelay CreateRelay()
        => new(_store!, new IdleListener(), _realtime, NullLogger.Instance);

    private async Task<Guid> CommandIdAsync(OrganizationId org, ConnectorCommandKind kind)
        => await this.ScalarAsync<Guid>(
            $"SELECT id FROM omni_connector_command WHERE organization_id = '{org.Value}' AND kind = {(short)kind} LIMIT 1;").ConfigureAwait(false);

    private async Task<(OrganizationId Org, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        _ = await _store!.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (org, accountId);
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
