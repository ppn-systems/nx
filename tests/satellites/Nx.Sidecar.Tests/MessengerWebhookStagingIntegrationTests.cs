// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Server.TestDoubles;
using Nx.Sidecar.Messenger;
using Xunit;

namespace Nx.Sidecar.Tests;

[Trait("Category", "Integration")]
public sealed class MessengerWebhookStagingIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresChannelAccountStore? _accounts;
    private PostgresInboundEventStore? _events;
    private PostgresExternalChannelAccountResolver? _resolver;
    private string _adminConnection = string.Empty;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _adminConnection = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(_adminConnection);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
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

        NpgsqlConnectionStringBuilder runtime = new(_adminConnection) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _accounts = new PostgresChannelAccountStore(_runtime);
        _events = new PostgresInboundEventStore(_runtime);
        _resolver = new PostgresExternalChannelAccountResolver(_runtime);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ValidMessage_StagesOneRowWithMidKeyAndNormalizedPayload()
    {
        OrganizationId organization = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        CapturingProcessor processor = new(this.NewProcessor(_events!));
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);

        using HttpResponseMessage response = await host.PostSignedAsync(Body(Event("PAGE-1", "PSID-1", "mid.1", "xin chào"))).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1L, await this.CountAsync(organization).ConfigureAwait(true));
        Assert.Equal("mid.1", await this.ScalarAsync<string>($"SELECT min(provider_event_key) FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        string json = await this.ScalarAsync<string>($"SELECT payload::text FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        InboundEventPayload payload = JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.Equal(InboundEventPayload.CurrentVersion, payload.V);
        Assert.Equal("PSID-1", payload.ThreadId);
        Assert.Equal("mid.1", payload.MessageId);
        Assert.Equal(1700000000000L, payload.TimestampMs);
        Assert.Equal("[unsupported]", payload.Placeholder);
        Assert.Equal("xin chào", payload.Text);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.TryGetProperty("object", out _));
        Assert.False(doc.RootElement.TryGetProperty("entry", out _));
        Assert.False(doc.RootElement.TryGetProperty("messaging", out _));
        Assert.Equal("4", await this.ScalarAsync<string>($"SELECT payload ->> 'v' FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("image", "[chat.photo]")]
    [InlineData("", "[unsupported]")]
    public async Task AttachmentMessage_StagesPlaceholderAndSourceUrlForTheConnector(string type, string placeholder)
    {
        OrganizationId organization = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(this.NewProcessor(_events!)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        string item = "{\"sender\":{\"id\":\"PSID-1\"},\"recipient\":{\"id\":\"PAGE\"},\"timestamp\":1700000000000,\"message\":{\"mid\":\"mid.a\","
            + "\"attachments\":[{\"type\":\"" + type + "\",\"payload\":{\"url\":\"https://scontent.xx.fbcdn.net/a.jpg\"}}]}}";

        using HttpResponseMessage response = await host.PostSignedAsync(Body(EntryJson("PAGE-1", item))).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string json = await this.ScalarAsync<string>($"SELECT payload::text FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        InboundEventPayload payload = JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.Equal(placeholder, payload.Placeholder);
        Assert.Equal("https://scontent.xx.fbcdn.net/a.jpg", Assert.Single(payload.Attachments!).SourceUrl);
    }

    [Fact]
    public async Task SameMidDeliveredThreeTimes_YieldsOneRow()
    {
        OrganizationId organization = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        CapturingProcessor processor = new(this.NewProcessor(_events!));
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        byte[] body = Body(Event("PAGE-1", "PSID-1", "mid.same", "hi"));

        for (int i = 0; i < 3; i++)
        {
            using HttpResponseMessage response = await host.PostSignedAsync(body).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(1L, await this.CountAsync(organization).ConfigureAwait(true));
        Assert.Equal([new(1, 0, 0, 0, false), new(0, 1, 0, 0, false), new(0, 1, 0, 0, false)], processor.Results);
    }

    [Fact]
    public async Task BatchWithTwoPagesAndTwoMessages_StagesEachUnderItsOwnAccount()
    {
        OrganizationId organizationA = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedPageAsync("PAGE-2").ConfigureAwait(true);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(this.NewProcessor(_events!)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        byte[] body = Utf8($"{{\"object\":\"page\",\"entry\":[{EntryJson("PAGE-1", Item("PSID-1", "mid.a", "a"))},{EntryJson("PAGE-2", Item("PSID-2", "mid.b", "b"))}]}}");

        using HttpResponseMessage response = await host.PostSignedAsync(body).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1L, await this.CountAsync(organizationA).ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync(organizationB).ConfigureAwait(true));

        // Organization A's runtime session cannot see organization B's row (forced row-level security).
        NpgsqlConnection connection = await _runtime!.OpenConnectionAsync().ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await connection.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand set = new($"SELECT set_config('nx.organization_id', '{organizationA.Value}', true);", connection, tx))
                {
                    _ = await set.ExecuteScalarAsync().ConfigureAwait(true);
                }

                using NpgsqlCommand count = new($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organizationB.Value}';", connection, tx);
                Assert.Equal(0L, (long)(await count.ExecuteScalarAsync().ConfigureAwait(true))!);
            }
        }
    }

    [Fact]
    public async Task UnknownPage_Returns200AndStagesNothing()
    {
        _ = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(this.NewProcessor(_events!)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);

        using HttpResponseMessage response = await host.PostSignedAsync(Body(Event("NOT-A-PAGE", "PSID-1", "mid.x", "hi"))).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_inbound_event;").ConfigureAwait(true));
    }

    [Fact]
    public async Task EchoDeliveryAndReadEvents_AreSkippedNotStaged()
    {
        OrganizationId organization = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(this.NewProcessor(_events!)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        string items = string.Join(
            ",",
            Item("PSID-1", "mid.customer", "hello"),
            "{\"sender\":{\"id\":\"PAGE-1\"},\"recipient\":{\"id\":\"PSID-1\"},\"timestamp\":1700000000001,\"message\":{\"mid\":\"mid.echo\",\"is_echo\":true,\"text\":\"bot\"}}",
            "{\"sender\":{\"id\":\"PSID-1\"},\"recipient\":{\"id\":\"PAGE-1\"},\"timestamp\":1700000000002,\"delivery\":{\"mids\":[\"mid.echo\"],\"watermark\":1}}",
            "{\"sender\":{\"id\":\"PSID-1\"},\"recipient\":{\"id\":\"PAGE-1\"},\"timestamp\":1700000000003,\"read\":{\"watermark\":1}}");
        byte[] body = Utf8($"{{\"object\":\"page\",\"entry\":[{EntryJson("PAGE-1", items)}]}}");

        using HttpResponseMessage response = await host.PostSignedAsync(body).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1L, await this.CountAsync(organization).ConfigureAwait(true));
        Assert.Equal("mid.customer", await this.ScalarAsync<string>($"SELECT provider_event_key FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task NotifyFires_WithIdsOnlyPayload()
    {
        OrganizationId organization = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(this.NewProcessor(_events!)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);

        NpgsqlConnection listener = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            TaskCompletionSource<string> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            listener.Notification += (_, e) => _ = received.TrySetResult($"{e.Channel}|{e.Payload}");
            using (NpgsqlCommand listen = new("LISTEN nx_omni_inbound;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            using HttpResponseMessage response = await host.PostSignedAsync(Body(Event("PAGE-1", "SENTINEL-PSID", "SENTINEL-MID", "SENTINEL-TEXT"))).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            while (!received.Task.IsCompleted)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            string[] parts = (await received.Task.ConfigureAwait(true)).Split('|');
            Assert.Equal("nx_omni_inbound", parts[0]);
            string[] ids = parts[1].Split(':');
            Assert.Equal(2, ids.Length);
            Assert.Equal(organization.Value, Guid.Parse(ids[0]));
            Assert.True(Guid.TryParse(ids[1], out _));
            Assert.DoesNotContain("SENTINEL", parts[1], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DatabaseDown_Returns503_ThenRetrySucceedsWithoutDuplicates()
    {
        OrganizationId organization = await this.SeedPageAsync("PAGE-1").ConfigureAwait(true);
        FailOnceStore store = new(_events!);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(this.NewProcessor(store)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        byte[] body = Body(Event("PAGE-1", "PSID-1", "mid.retry", "hi"));

        using (HttpResponseMessage first = await host.PostSignedAsync(body).ConfigureAwait(true))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        }

        using (HttpResponseMessage retry = await host.PostSignedAsync(body).ConfigureAwait(true))
        {
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        }

        Assert.Equal(1L, await this.CountAsync(organization).ConfigureAwait(true));
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    private static string Item(string psid, string mid, string text)
        => $"{{\"sender\":{{\"id\":\"{psid}\"}},\"recipient\":{{\"id\":\"PAGE\"}},\"timestamp\":1700000000000,\"message\":{{\"mid\":\"{mid}\",\"text\":\"{text}\"}}}}";

    private static string EntryJson(string pageId, string items)
        => $"{{\"id\":\"{pageId}\",\"time\":1700000000000,\"messaging\":[{items}]}}";

    private static string Event(string pageId, string psid, string mid, string text)
        => EntryJson(pageId, Item(psid, mid, text));

    private static byte[] Body(string entry) => Utf8($"{{\"object\":\"page\",\"entry\":[{entry}]}}");

    private MessengerWebhookProcessor NewProcessor(IInboundEventStore store)
        => new(_resolver!, store, NullLogger<MessengerWebhookProcessor>.Instance);

    private async Task<OrganizationId> SeedPageAsync(string pageId)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', 'fb-{organization.Value:N}', 'Fb test', 1);").ConfigureAwait(false);
        ChannelAccountRecord account = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Page",
            ExternalAccountUid = pageId,
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        };
        _ = await _accounts!.UpsertChannelAccountAsync(account).ConfigureAwait(false);
        return organization;
    }

    private Task<long> CountAsync(OrganizationId organization)
        => this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}';");

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private sealed class CapturingProcessor(MessengerWebhookProcessor inner) : IMessengerWebhookProcessor
    {
        public List<MessengerWebhookResult> Results { get; } = [];

        public async Task<MessengerWebhookResult> ProcessAsync(ReadOnlyMemory<byte> verifiedBody, CancellationToken ct)
        {
            MessengerWebhookResult result = await inner.ProcessAsync(verifiedBody, ct).ConfigureAwait(false);
            this.Results.Add(result);
            return result;
        }
    }

    private sealed class FailOnceStore(IInboundEventStore inner) : IInboundEventStore
    {
        private int _failed;

        public Task<bool> TryEnqueueInboundEventAsync(OrganizationId organizationId, Guid channelAccountId, string providerEventKey, string payloadJson, CancellationToken ct = default)
            => Interlocked.Exchange(ref _failed, 1) == 0
                ? throw new InvalidOperationException("database down")
                : inner.TryEnqueueInboundEventAsync(organizationId, channelAccountId, providerEventKey, payloadJson, ct);

        public Task<bool> InboundEventExistsAsync(OrganizationId organizationId, Guid channelAccountId, string providerEventKey, CancellationToken ct = default)
            => inner.InboundEventExistsAsync(organizationId, channelAccountId, providerEventKey, ct);

        public Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
            => inner.ClaimInboundEventsAsync(organizationId, limit, ct);

        public Task MarkInboundEventProcessedAsync(OrganizationId organizationId, Guid eventId, CancellationToken ct = default)
            => inner.MarkInboundEventProcessedAsync(organizationId, eventId, ct);

        public Task ReleaseInboundEventAsync(OrganizationId organizationId, Guid eventId, string errorCode, TimeSpan retryDelay, CancellationToken ct = default)
            => inner.ReleaseInboundEventAsync(organizationId, eventId, errorCode, retryDelay, ct);

        public Task DeadLetterInboundEventAsync(OrganizationId organizationId, Guid eventId, string errorCode, CancellationToken ct = default)
            => inner.DeadLetterInboundEventAsync(organizationId, eventId, errorCode, ct);

        public Task<int> CountDeadLetteredInboundEventsAsync(OrganizationId organizationId, CancellationToken ct = default)
            => inner.CountDeadLetteredInboundEventsAsync(organizationId, ct);

        public Task<int> RedactProcessedInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset processedBefore, int limit, CancellationToken ct = default)
            => inner.RedactProcessedInboundPayloadsAsync(organizationId, processedBefore, limit, ct);

        public Task<int> RedactDeadLetteredInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset deadLetteredBefore, int limit, CancellationToken ct = default)
            => inner.RedactDeadLetteredInboundPayloadsAsync(organizationId, deadLetteredBefore, limit, ct);
    }
}
