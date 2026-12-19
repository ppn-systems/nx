// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Store-level tests of the Messenger media hold, the connector claim and the completion of an awaiting-media event (PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelMessengerMediaHoldIntegrationTests : IAsyncLifetime
{
    private const string Url = "https://scontent.xx.fbcdn.net/v/t1/a.jpg?sig=SECRET";

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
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
        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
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

    [Fact]
    public async Task Claim_SkipsAwaitingMediaEvent_ForTheHost_UntilTheHoldExpires()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("hold").ConfigureAwait(true);
        PostgresInboundEventStore fresh = new(_runtimeDataSource!);
        Assert.True(await fresh.TryEnqueueInboundEventAsync(org, account, "mid-fresh", MediaPayload("mid-fresh")).ConfigureAwait(true));
        Assert.True(await fresh.TryEnqueueInboundEventAsync(org, account, "mid-text", TextPayload("mid-text")).ConfigureAwait(true));

        IReadOnlyList<InboundEventRecord> held = await fresh.ClaimInboundEventsAsync(org, 10).ConfigureAwait(true);

        Assert.Equal("mid-text", Assert.Single(held).ProviderEventKey);

        // The same kind of event received 11 minutes ago (the clock of the store is the receive time) is applied by the Host.
        FakeTimeProvider past = new(DateTimeOffset.UtcNow - IMessengerMediaEventStore.MessengerMediaHold - TimeSpan.FromMinutes(1));
        PostgresInboundEventStore old = new(_runtimeDataSource!, past);
        Assert.True(await old.TryEnqueueInboundEventAsync(org, account, "mid-old", MediaPayload("mid-old")).ConfigureAwait(true));

        IReadOnlyList<InboundEventRecord> after = await fresh.ClaimInboundEventsAsync(org, 10).ConfigureAwait(true);

        Assert.Equal("mid-old", Assert.Single(after).ProviderEventKey);
    }

    [Fact]
    public async Task ClaimMessengerMedia_ReturnsOnlyAwaitingEventsOfTheNamedAccountAndOrg()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("media-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid accountB) = await this.SeedAccountAsync("media-b").ConfigureAwait(true);
        Guid accountA2 = await this.AddAccountAsync(orgA, ChannelKind.FacebookPage, "page-a2-" + orgA.Value.ToString("N")).ConfigureAwait(true);
        Guid zalo = await this.AddAccountAsync(orgA, ChannelKind.ZaloPersonal, "zalo-" + orgA.Value.ToString("N")).ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresMessengerMediaEventStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(orgA, accountA, "a-media", MediaPayload("a-media")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(orgA, accountA, "a-text", TextPayload("a-text")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(orgA, accountA2, "a2-media", MediaPayload("a2-media")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(orgB, accountB, "b-media", MediaPayload("b-media")).ConfigureAwait(true));
        string zaloPayload = JsonSerializer.Serialize(
            new ZaloInboundPayload(1, "t", "u", "n", "m1", "c1", "chat.photo", 1, false, null, [new ZaloInboundAttachment(Url, "a.jpg", "chat.photo")]),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(orgA, zalo, "zalo-media", zaloPayload).ConfigureAwait(true));

        IReadOnlyList<InboundEventRecord> claimed = await store.ClaimMessengerMediaEventsAsync(orgA, accountA, 10).ConfigureAwait(true);

        InboundEventRecord only = Assert.Single(claimed);
        Assert.Equal("a-media", only.ProviderEventKey);
        Assert.Equal(1, only.Attempts);
        Assert.Equal(ChannelKind.FacebookPage, only.ChannelKind);
        Assert.Empty(await store.ClaimMessengerMediaEventsAsync(orgB, accountA, 10).ConfigureAwait(true));
        Assert.Empty(await store.ClaimMessengerMediaEventsAsync(orgA, zalo, 10).ConfigureAwait(true));
        Assert.Empty(await store.ClaimMessengerMediaEventsAsync(orgA, accountA, 10).ConfigureAwait(true));
        Assert.Equal("b-media", Assert.Single(await store.ClaimMessengerMediaEventsAsync(orgB, accountB, 10).ConfigureAwait(true)).ProviderEventKey);
    }

    [Fact]
    public async Task CompleteMessengerMedia_RewritesPayload_ResetsAttempts_AndNotifiesHost()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("complete").ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresMessengerMediaEventStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(org, account, "mid-1", MediaPayload("mid-1")).ConfigureAwait(true));
        InboundEventRecord claimed = Assert.Single(await store.ClaimMessengerMediaEventsAsync(org, account, 10).ConfigureAwait(true));
        string rewritten = JsonSerializer.Serialize(
            new MessengerInboundPayload(2, "page-1", "psid-1", "mid-1", 1, MessengerInboundPayload.KindMessage, null, [new MessengerInboundAttachment("image", null, "image.jpg", Guid.CreateVersion7(), "image/jpeg", 10)]),
            OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);

        string? notification = null;
        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            TaskCompletionSource<string> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            listener.Notification += (_, e) => received.TrySetResult(e.Payload);
            using (NpgsqlCommand listen = new("LISTEN nx_omni_inbound", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Assert.True(await store.CompleteMessengerMediaAsync(org, claimed.Id, rewritten, "media_dead_letter:Transport").ConfigureAwait(true));

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (!received.Task.IsCompleted && !timeout.IsCancellationRequested)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            notification = await received.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }

        Assert.Equal($"{org.Value}:{claimed.Id}", notification);
        Assert.Equal((short)0, await this.ScalarAsync<short>($"SELECT attempts FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        Assert.False(await this.ScalarAsync<bool>($"SELECT payload ? 'url' OR jsonb_path_exists(payload, '$.attachments[*].url') FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        Assert.Equal("media_dead_letter:Transport", await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT claimed_at IS NULL AND next_attempt_at IS NULL FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));

        // The Host now claims it at once, as a version 2 payload.
        Assert.Equal(claimed.Id, Assert.Single(await hostStore.ClaimInboundEventsAsync(org, 10).ConfigureAwait(true)).Id);
    }

    [Fact]
    public async Task CompleteMessengerMedia_IsNoOp_WhenAlreadyProcessedOrRewritten()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("noop").ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresMessengerMediaEventStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(org, account, "mid-1", MediaPayload("mid-1")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(org, account, "mid-2", MediaPayload("mid-2")).ConfigureAwait(true));
        IReadOnlyList<InboundEventRecord> claimed = await store.ClaimMessengerMediaEventsAsync(org, account, 10).ConfigureAwait(true);
        InboundEventRecord first = claimed[0];
        InboundEventRecord second = claimed[1];
        await hostStore.MarkInboundEventProcessedAsync(org, first.Id).ConfigureAwait(true);
        string v2 = "{\"v\":2,\"psid\":\"psid-1\",\"attachments\":[{\"type\":\"image\"}]}";

        Assert.False(await store.CompleteMessengerMediaAsync(org, first.Id, v2, null).ConfigureAwait(true));
        Assert.True(await store.CompleteMessengerMediaAsync(org, second.Id, v2, null).ConfigureAwait(true));
        Assert.False(await store.CompleteMessengerMediaAsync(org, second.Id, v2, null).ConfigureAwait(true));
        Assert.False(await store.CompleteMessengerMediaAsync(OrganizationId.NewVersion7(), second.Id, v2, null).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReleaseMessengerMedia_SchedulesRetry_AndRejectsNegativeDelay()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("release").ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresMessengerMediaEventStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(org, account, "mid-1", MediaPayload("mid-1")).ConfigureAwait(true));
        InboundEventRecord claimed = Assert.Single(await store.ClaimMessengerMediaEventsAsync(org, account, 10).ConfigureAwait(true));

        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.ReleaseMessengerMediaAsync(org, claimed.Id, "media_transient:Timeout", TimeSpan.FromSeconds(-1))).ConfigureAwait(true);
        Assert.True(await store.ReleaseMessengerMediaAsync(org, claimed.Id, "media_transient:Timeout", TimeSpan.FromSeconds(3600)).ConfigureAwait(true));

        Assert.Empty(await store.ClaimMessengerMediaEventsAsync(org, account, 10).ConfigureAwait(true));
        Assert.Equal("media_transient:Timeout", await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        await this.ExecAsync($"UPDATE omni_inbound_event SET next_attempt_at = now() - interval '1 second' WHERE organization_id = '{org.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true);
        InboundEventRecord again = Assert.Single(await store.ClaimMessengerMediaEventsAsync(org, account, 10).ConfigureAwait(true));
        Assert.Equal(2, again.Attempts);
        Assert.False(await store.ReleaseMessengerMediaAsync(OrganizationId.NewVersion7(), claimed.Id, "x", TimeSpan.Zero).ConfigureAwait(true));
    }

    private static string MediaPayload(string mid)
        => JsonSerializer.Serialize(
            new MessengerInboundPayload(1, "page-1", "psid-1", mid, 1_800_000_000_000, MessengerInboundPayload.KindMessage, null, [new MessengerInboundAttachment("image", Url)]),
            OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);

    private static string TextPayload(string mid)
        => JsonSerializer.Serialize(
            new MessengerInboundPayload(1, "page-1", "psid-1", mid, 1_800_000_000_000, MessengerInboundPayload.KindMessage, "hello", []),
            OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);

    private async Task<(OrganizationId Org, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);
        return (org, await this.AddAccountAsync(org, ChannelKind.FacebookPage, "page-" + org.Value.ToString("N")).ConfigureAwait(false));
    }

    private async Task<Guid> AddAccountAsync(OrganizationId org, ChannelKind kind, string externalUid)
    {
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = accountId,
            Kind = kind,
            DisplayName = "Account",
            ExternalAccountUid = externalUid,
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return accountId;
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
}
