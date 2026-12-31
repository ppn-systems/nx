// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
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
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>Store-level tests of the media hold, the connector claim and the completion of an awaiting-media event (PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelMediaHoldIntegrationTests : IAsyncLifetime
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
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("hold").ConfigureAwait(true);
        PostgresInboundEventStore fresh = new(_runtimeDataSource!);
        Assert.True(await fresh.TryEnqueueInboundEventAsync(organization, account, "mid-fresh", MediaPayload("mid-fresh")).ConfigureAwait(true));
        Assert.True(await fresh.TryEnqueueInboundEventAsync(organization, account, "mid-text", TextPayload("mid-text")).ConfigureAwait(true));

        IReadOnlyList<InboundEventRecord> held = await fresh.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true);

        Assert.Equal("mid-text", Assert.Single(held).ProviderEventKey);

        // The same kind of event received 11 minutes ago (the clock of the store is the receive time) is applied by the Host.
        FakeTimeProvider past = new(DateTimeOffset.UtcNow - IInboundMediaStore.MediaHold - TimeSpan.FromMinutes(1));
        PostgresInboundEventStore old = new(_runtimeDataSource!, past);
        Assert.True(await old.TryEnqueueInboundEventAsync(organization, account, "mid-old", MediaPayload("mid-old")).ConfigureAwait(true));

        IReadOnlyList<InboundEventRecord> after = await fresh.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true);

        Assert.Equal("mid-old", Assert.Single(after).ProviderEventKey);
    }

    [Fact]
    public async Task ClaimMedia_ReturnsOnlyAwaitingEventsOfTheNamedAccountAndOrganization()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("media-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("media-b").ConfigureAwait(true);
        Guid accountA2 = await this.AddAccountAsync(organizationA, ChannelKind.FacebookPage, "page-a2-" + organizationA.Value.ToString("N")).ConfigureAwait(true);
        Guid zalo = await this.AddAccountAsync(organizationA, ChannelKind.ZaloPersonal, "zalo-" + organizationA.Value.ToString("N")).ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresInboundMediaStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organizationA, accountA, "a-media", MediaPayload("a-media")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organizationA, accountA, "a-text", TextPayload("a-text")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organizationA, accountA2, "a2-media", MediaPayload("a2-media")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organizationB, accountB, "b-media", MediaPayload("b-media")).ConfigureAwait(true));
        string zaloPayload = JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "t", "m1", Attachments: [new InboundEventAttachment("chat.photo", "a.jpg")]),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organizationA, zalo, "zalo-media", zaloPayload).ConfigureAwait(true));

        IReadOnlyList<InboundEventRecord> claimed = await store.ClaimMediaEventsAsync(organizationA, accountA, 10).ConfigureAwait(true);

        InboundEventRecord only = Assert.Single(claimed);
        Assert.Equal("a-media", only.ProviderEventKey);
        Assert.Equal(1, only.Attempts);
        Assert.Equal(ChannelKind.FacebookPage, only.ChannelKind);
        Assert.Empty(await store.ClaimMediaEventsAsync(organizationB, accountA, 10).ConfigureAwait(true));
        Assert.Empty(await store.ClaimMediaEventsAsync(organizationA, zalo, 10).ConfigureAwait(true));
        Assert.Empty(await store.ClaimMediaEventsAsync(organizationA, accountA, 10).ConfigureAwait(true));
        Assert.Equal("b-media", Assert.Single(await store.ClaimMediaEventsAsync(organizationB, accountB, 10).ConfigureAwait(true)).ProviderEventKey);
    }

    [Fact]
    public async Task CompleteMedia_RewritesPayload_ResetsAttempts_AndNotifiesHost()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("complete").ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresInboundMediaStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organization, account, "mid-1", MediaPayload("mid-1")).ConfigureAwait(true));
        InboundEventRecord claimed = Assert.Single(await store.ClaimMediaEventsAsync(organization, account, 10).ConfigureAwait(true));
        string rewritten = JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "psid-1", "mid-1", Attachments: [new InboundEventAttachment("image", "image.jpg", Guid.CreateVersion7(), "image/jpeg", 10)]),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);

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

            Assert.True(await store.CompleteMediaAsync(organization, claimed.Id, rewritten, "media_dead_letter:Transport").ConfigureAwait(true));

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (!received.Task.IsCompleted && !timeout.IsCancellationRequested)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            notification = await received.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }

        Assert.Equal($"{organization.Value}:{claimed.Id}", notification);
        Assert.Equal((short)0, await this.ScalarAsync<short>($"SELECT attempts FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        Assert.False(await this.ScalarAsync<bool>($"SELECT jsonb_path_exists(payload, '$.attachments[*].sourceUrl') FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        Assert.Equal("media_dead_letter:Transport", await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT claimed_at IS NULL AND next_attempt_at IS NULL FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));

        // The Host now claims it at once, without any source URL.
        Assert.Equal(claimed.Id, Assert.Single(await hostStore.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true)).Id);
    }

    [Fact]
    public async Task CompleteAndReleaseMedia_AreNoOps_WhenProcessedRewrittenOrDeadLettered()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("noop").ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresInboundMediaStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organization, account, "mid-1", MediaPayload("mid-1")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organization, account, "mid-2", MediaPayload("mid-2")).ConfigureAwait(true));
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organization, account, "mid-3", MediaPayload("mid-3")).ConfigureAwait(true));
        IReadOnlyList<InboundEventRecord> claimed = await store.ClaimMediaEventsAsync(organization, account, 10).ConfigureAwait(true);
        InboundEventRecord first = claimed[0];
        InboundEventRecord second = claimed[1];
        InboundEventRecord third = claimed[2];
        await hostStore.MarkInboundEventProcessedAsync(organization, first.Id).ConfigureAwait(true);
        await hostStore.DeadLetterInboundEventAsync(organization, third.Id, "test").ConfigureAwait(true);
        string rehosted = "{\"v\":4,\"threadId\":\"psid-1\",\"attachments\":[{\"type\":\"image\"}]}";

        Assert.False(await store.CompleteMediaAsync(organization, first.Id, rehosted, null).ConfigureAwait(true));
        Assert.True(await store.CompleteMediaAsync(organization, second.Id, rehosted, null).ConfigureAwait(true));
        Assert.False(await store.CompleteMediaAsync(organization, second.Id, rehosted, null).ConfigureAwait(true));
        Assert.False(await store.CompleteMediaAsync(OrganizationId.NewVersion7(), second.Id, rehosted, null).ConfigureAwait(true));
        Assert.False(await store.ReleaseMediaAsync(organization, third.Id, "media_transient:Timeout", TimeSpan.Zero).ConfigureAwait(true));
        Assert.False(await store.CompleteMediaAsync(organization, third.Id, rehosted, null).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReleaseMedia_SchedulesRetry_AndRejectsNegativeDelay()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("release").ConfigureAwait(true);
        PostgresInboundEventStore hostStore = new(_runtimeDataSource!);
        PostgresInboundMediaStore store = new(_runtimeDataSource!);
        Assert.True(await hostStore.TryEnqueueInboundEventAsync(organization, account, "mid-1", MediaPayload("mid-1")).ConfigureAwait(true));
        InboundEventRecord claimed = Assert.Single(await store.ClaimMediaEventsAsync(organization, account, 10).ConfigureAwait(true));

        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.ReleaseMediaAsync(organization, claimed.Id, "media_transient:Timeout", TimeSpan.FromSeconds(-1))).ConfigureAwait(true);
        Assert.True(await store.ReleaseMediaAsync(organization, claimed.Id, "media_transient:Timeout", TimeSpan.FromSeconds(3600)).ConfigureAwait(true));

        Assert.Empty(await store.ClaimMediaEventsAsync(organization, account, 10).ConfigureAwait(true));
        Assert.Equal("media_transient:Timeout", await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true));
        await this.ExecAsync($"UPDATE omni_inbound_event SET next_attempt_at = now() - interval '1 second' WHERE organization_id = '{organization.Value}' AND id = '{claimed.Id}';").ConfigureAwait(true);
        InboundEventRecord again = Assert.Single(await store.ClaimMediaEventsAsync(organization, account, 10).ConfigureAwait(true));
        Assert.Equal(2, again.Attempts);
        Assert.False(await store.ReleaseMediaAsync(OrganizationId.NewVersion7(), claimed.Id, "x", TimeSpan.Zero).ConfigureAwait(true));
    }

    private static string MediaPayload(string mid)
        => JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "psid-1", mid, TimestampMs: 1_800_000_000_000, Attachments: [new InboundEventAttachment("image", SourceUrl: Url)]),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);

    private static string TextPayload(string mid)
        => JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "psid-1", mid, TimestampMs: 1_800_000_000_000, Text: "hello"),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return (organization, await this.AddAccountAsync(organization, ChannelKind.FacebookPage, "page-" + organization.Value.ToString("N")).ConfigureAwait(false));
    }

    private async Task<Guid> AddAccountAsync(OrganizationId organization, ChannelKind kind, string externalUid)
    {
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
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
