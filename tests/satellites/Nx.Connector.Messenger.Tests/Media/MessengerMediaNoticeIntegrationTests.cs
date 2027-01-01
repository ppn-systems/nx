// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Inbound;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Runtime;
using Nx.Connector.Messenger.Tests.Graph;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Media;

/// <summary>Which stored events wake the connector, over the real trigger, listener and stores, as the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class MessengerMediaNoticeIntegrationTests : IAsyncLifetime, IDisposable
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _page = Guid.CreateVersion7();
    private readonly Guid _otherPage = Guid.CreateVersion7();
    private readonly Guid _otherPlatform = Guid.CreateVersion7();

    private readonly SemaphoreSlim _concurrency = new(1);
    private readonly FakeGraphHandler _graph = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private string _runtimeConnectionString = string.Empty;
    private PostgresInboundEventStore _events = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
        await this.ExecuteAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        await this.ExecuteAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{_organization.Value}', 'fb-notice', 'fb-notice', 1)").ConfigureAwait(false);
        await this.SeedAccountAsync(_page, ChannelKind.FacebookPage).ConfigureAwait(false);
        await this.SeedAccountAsync(_otherPage, ChannelKind.FacebookPage).ConfigureAwait(false);
        await this.SeedAccountAsync(_otherPlatform, ChannelKind.ZaloPersonal).ConfigureAwait(false);

        NpgsqlConnectionStringBuilder runtime = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeConnectionString = runtime.ConnectionString;
        _runtimeDataSource = PostgresDataSourceFactory.Create(_runtimeConnectionString);
        _events = new PostgresInboundEventStore(_runtimeDataSource);
    }

    public void Dispose()
    {
        _concurrency.Dispose();
        _graph.Dispose();
        _adminDataSource?.Dispose();
        _runtimeDataSource?.Dispose();
    }

    public async Task DisposeAsync()
    {
        this.Dispose();
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task OnlyAFileOfAServedPage_WakesTheConnector_AndOnlyForThatPage()
    {
        await using Harness harness = this.Start(new FakeTimeProvider());
        await harness.StartedAsync().ConfigureAwait(true);

        _ = await this.EnqueueAsync(_page, "text", sourceUrl: null).ConfigureAwait(true);
        _ = await this.EnqueueAsync(_otherPlatform, "other-text", sourceUrl: null).ConfigureAwait(true);
        _ = await this.EnqueueAsync(_otherPlatform, "other-picture", "https://cdn.example.com/a.jpg").ConfigureAwait(true);

        // Notices arrive in commit order, so this last one shows that those before it have been handled.
        _ = await this.EnqueueAsync(_page, "picture", "https://cdn.example.com/b.jpg").ConfigureAwait(true);
        Assert.Equal(_page, await harness.NextSignalAsync().ConfigureAwait(true));
        await harness.Pump.WhenIdleAsync().WaitAsync(s_patience).ConfigureAwait(true);

        Assert.False(harness.TryNextSignal());
        Assert.Equal("media_not_configured", await this.ErrorOfAsync("picture").ConfigureAwait(true));
    }

    [Fact]
    public async Task APictureWithoutANotice_AsAgainstAnOlderSchema_IsFetchedByTheSweep()
    {
        await this.ExecuteAsync("DROP TRIGGER trg_omni_inbound_event_media_notify ON omni_inbound_event").ConfigureAwait(true);
        FakeTimeProvider time = new();
        await using Harness harness = this.Start(time);
        await harness.StartedAsync().ConfigureAwait(true);

        _ = await this.EnqueueAsync(_page, "picture", "https://cdn.example.com/b.jpg").ConfigureAwait(true);
        time.Advance(TimeSpan.FromSeconds(30));
        _ = await harness.NextSignalAsync().ConfigureAwait(true);
        _ = await harness.NextSignalAsync().ConfigureAwait(true);
        await harness.Pump.WhenIdleAsync().WaitAsync(s_patience).ConfigureAwait(true);

        Assert.Equal("media_not_configured", await this.ErrorOfAsync("picture").ConfigureAwait(true));
    }

    // A connector of the release before listens to nx_omni_inbound only, and must hear of a picture there as it did.
    [Fact]
    public async Task EveryEventIsStillToldOnTheInboundChannel_AndAFileOnTheMediaChannelToo()
    {
        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            List<(string Channel, string Payload)> notices = [];
            listener.Notification += (_, e) => notices.Add((e.Channel, e.Payload));
            using (NpgsqlCommand listen = new("LISTEN nx_omni_inbound; LISTEN nx_omni_media;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            _ = await this.EnqueueAsync(_page, "text", sourceUrl: null).ConfigureAwait(true);
            _ = await this.EnqueueAsync(_page, "picture", "https://cdn.example.com/b.jpg").ConfigureAwait(true);
            using CancellationTokenSource patience = new(s_patience);
            while (notices.Count < 3)
            {
                await listener.WaitAsync(patience.Token).ConfigureAwait(true);
            }

            string text = $"{_organization.Value}:{await this.IdOfAsync("text").ConfigureAwait(true)}";
            string picture = $"{_organization.Value}:{await this.IdOfAsync("picture").ConfigureAwait(true)}";
            Assert.Equal(
                [
                    ("nx_omni_inbound", text),
                    ("nx_omni_inbound", picture),
                    ("nx_omni_media", $"{picture}:{_page}"),
                ],
                notices.OrderBy(static n => n.Channel, StringComparer.Ordinal).ThenBy(n => n.Payload == text ? 0 : 1));
        }
    }

    private Harness Start(TimeProvider time)
    {
        PostgresChannelAccountStore accounts = new(_runtimeDataSource!);
        MessengerInboundMediaProcessor processor = new(
            _events, new PostgresInboundMediaStore(_runtimeDataSource!), accounts, rehoster: null, _concurrency, NullLogger.Instance);
        MessengerMediaPump pump = new(processor, NullLogger.Instance);
        System.Net.Http.HttpClient http = TestData.Http(_graph);
        MessengerOutboundDelivery sender = new(
            new PostgresOutboundJobStore(_runtimeDataSource!),
            accounts,
            new MessengerGraphClient(http, "v21.0", NullLogger.Instance),
            TestData.Options(),
            TimeProvider.System,
            NullLogger.Instance,
            TestData.MediaGate);
        RecordingSignal signal = new(pump);
        MessengerConnectorSupervisor supervisor = new(
            new PostgresChannelRegistryStore(_runtimeDataSource!),
            accounts,
            new PostgresNotificationListener(_runtimeConnectionString),
            sender,
            signal,
            TimeSpan.FromSeconds(30),
            time,
            NullLogger.Instance);
        return new Harness(supervisor, signal, pump, http);
    }

    private Task<bool> EnqueueAsync(Guid account, string key, string? sourceUrl)
    {
        InboundEventPayload payload = new(
            InboundEventPayload.CurrentVersion,
            "thread",
            key,
            Attachments: sourceUrl is null ? null : [new InboundEventAttachment("image", SourceUrl: sourceUrl)]);
        return _events.TryEnqueueInboundEventAsync(
            _organization, account, key, JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload));
    }

    private Task SeedAccountAsync(Guid account, ChannelKind kind)
        => this.ExecuteAsync(
            $"""
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id)
            VALUES ('{_organization.Value}', '{account}', {(int)kind}, 'Page', {(int)Nx.Contracts.Omnichannel.Accounts.ChannelAccountState.Active}, '{Guid.CreateVersion7()}');
            INSERT INTO omni_channel_account_registry (channel_account_id, organization_id, channel_kind)
            VALUES ('{account}', '{_organization.Value}', {(int)kind})
            ON CONFLICT DO NOTHING;
            """);

    private async Task<string> ErrorOfAsync(string key)
        => (string)await this.ScalarAsync($"SELECT last_error FROM omni_inbound_event WHERE provider_event_key = '{key}'").ConfigureAwait(false);

    private async Task<Guid> IdOfAsync(string key)
        => (Guid)await this.ScalarAsync($"SELECT id FROM omni_inbound_event WHERE provider_event_key = '{key}'").ConfigureAwait(false);

    private async Task<object> ScalarAsync(string sql)
    {
        NpgsqlConnection connection = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(sql, connection);
            return (await command.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecuteAsync(string sql)
    {
        NpgsqlConnection connection = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(sql, connection);
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed class RecordingSignal(IMessengerMediaSignal inner) : IMessengerMediaSignal
    {
        public System.Threading.Channels.Channel<Guid> Signals { get; } = System.Threading.Channels.Channel.CreateUnbounded<Guid>();

        public void Signal(OrganizationId organizationId, Guid channelAccountId, CancellationToken shutdown)
        {
            inner.Signal(organizationId, channelAccountId, shutdown);
            _ = this.Signals.Writer.TryWrite(channelAccountId);
        }

        public Task WhenIdleAsync() => inner.WhenIdleAsync();
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly RecordingSignal _signal;
        private readonly System.Net.Http.HttpClient _http;
        private readonly Task _run;

        public Harness(MessengerConnectorSupervisor supervisor, RecordingSignal signal, MessengerMediaPump pump, System.Net.Http.HttpClient http)
        {
            _signal = signal;
            _http = http;
            this.Pump = pump;
            _run = supervisor.RunAsync(_stop.Token);
        }

        public MessengerMediaPump Pump { get; }

        // The pass that follows LISTEN signals both Pages once; from then on only a notice or a later sweep signals.
        public async Task StartedAsync()
        {
            _ = await this.NextSignalAsync().ConfigureAwait(false);
            _ = await this.NextSignalAsync().ConfigureAwait(false);
            await this.Pump.WhenIdleAsync().WaitAsync(s_patience).ConfigureAwait(false);
        }

        public async Task<Guid> NextSignalAsync()
        {
            using CancellationTokenSource patience = new(s_patience);
            return await _signal.Signals.Reader.ReadAsync(patience.Token).ConfigureAwait(false);
        }

        public bool TryNextSignal() => _signal.Signals.Reader.TryRead(out _);

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            await _run.WaitAsync(s_patience).ConfigureAwait(false);
            _stop.Dispose();
            _http.Dispose();
        }
    }
}
