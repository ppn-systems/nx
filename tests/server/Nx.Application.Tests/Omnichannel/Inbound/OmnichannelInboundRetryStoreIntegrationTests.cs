// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>Store-level tests of the inbound-event backoff, dead-letter and claim rules (PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelInboundRetryStoreIntegrationTests : IAsyncLifetime
{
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

        NpgsqlConnection conn = await _adminDataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                        CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                    END IF;
                END
                $$;
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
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
    public async Task ReleaseInboundEvent_WithDelay_IsNotClaimableUntilDue()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("release-delay").ConfigureAwait(true);
        InboundEventRecord first = await this.EnqueueAndClaimAsync(organization, account, "k1").ConfigureAwait(true);

        await _stores!.InboundEvents.ReleaseInboundEventAsync(organization, first.Id, "boom", TimeSpan.FromSeconds(3600)).ConfigureAwait(true);

        Assert.Empty(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
        await this.ExecAsync($"UPDATE omni_inbound_event SET next_attempt_at = now() - interval '1 second' WHERE organization_id = '{organization.Value}' AND id = '{first.Id}';").ConfigureAwait(true);
        InboundEventRecord again = Assert.Single(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(2, again.Attempts);
    }

    [Fact]
    public async Task ReleaseInboundEvent_ZeroDelay_IsClaimableAtOnce()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("release-zero").ConfigureAwait(true);
        InboundEventRecord first = await this.EnqueueAndClaimAsync(organization, account, "k1").ConfigureAwait(true);

        await _stores!.InboundEvents.ReleaseInboundEventAsync(organization, first.Id, "boom", TimeSpan.Zero).ConfigureAwait(true);

        InboundEventRecord again = Assert.Single(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
        Assert.Equal(2, again.Attempts);
    }

    [Fact]
    public async Task DeadLetterInboundEvent_IsNeverClaimedAgain_AndRecordsTheCode()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("dead-a").ConfigureAwait(true);
        InboundEventRecord first = await this.EnqueueAndClaimAsync(organization, account, "poison").ConfigureAwait(true);

        await _stores!.InboundEvents.DeadLetterInboundEventAsync(organization, first.Id, "unsupported_payload_version").ConfigureAwait(true);

        for (int i = 0; i < 3; i++)
        {
            Assert.Empty(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
        }

        Assert.True(await this.ScalarAsync<bool>($"SELECT dead_lettered_at IS NOT NULL FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT processed_at IS NULL FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal("unsupported_payload_version", await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(1, await _stores.InboundEvents.CountDeadLetteredInboundEventsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeadLetterInboundEvent_IsOrganizationScoped()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("scope-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("scope-b").ConfigureAwait(true);
        InboundEventRecord eventA = await this.EnqueueAndClaimAsync(organizationA, accountA, "k1").ConfigureAwait(true);

        await _stores!.InboundEvents.DeadLetterInboundEventAsync(organizationB, eventA.Id, "cross_organization").ConfigureAwait(true);
        await _stores.InboundEvents.ReleaseInboundEventAsync(organizationB, eventA.Id, "cross_organization", TimeSpan.FromSeconds(3600)).ConfigureAwait(true);

        Assert.False(await this.ScalarAsync<bool>($"SELECT dead_lettered_at IS NOT NULL FROM omni_inbound_event WHERE organization_id = '{organizationA.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT next_attempt_at IS NULL FROM omni_inbound_event WHERE organization_id = '{organizationA.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT claimed_at IS NOT NULL FROM omni_inbound_event WHERE organization_id = '{organizationA.Value}';").ConfigureAwait(true));

        await _stores.InboundEvents.DeadLetterInboundEventAsync(organizationA, eventA.Id, "unsupported_payload_version").ConfigureAwait(true);
        Assert.Equal(0, await _stores.InboundEvents.CountDeadLetteredInboundEventsAsync(organizationB).ConfigureAwait(true));
        Assert.Equal(1, await _stores.InboundEvents.CountDeadLetteredInboundEventsAsync(organizationA).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimInboundEvents_StaleLease_IsStillReclaimedAfterFiveMinutes()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("stale-a").ConfigureAwait(true);
        InboundEventRecord first = await this.EnqueueAndClaimAsync(organization, account, "k1").ConfigureAwait(true);
        Assert.Empty(await _stores!.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE omni_inbound_event SET claimed_at = now() - interval '6 minutes' WHERE organization_id = '{organization.Value}' AND id = '{first.Id}';").ConfigureAwait(true);

        InboundEventRecord again = Assert.Single(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(2, again.Attempts);
    }

    [Fact]
    public async Task ClaimInboundEvents_TwoConcurrentClaimersWithBackoffRows_GetDisjointDueRows()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("concurrent-a").ConfigureAwait(true);
        for (int i = 0; i < 12; i++)
        {
            Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "k" + i, "{\"v\":99}").ConfigureAwait(true));
        }

        IReadOnlyList<InboundEventRecord> all = await _stores!.InboundEvents.ClaimInboundEventsAsync(organization, 50).ConfigureAwait(true);
        Assert.Equal(12, all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            await _stores.InboundEvents.ReleaseInboundEventAsync(organization, all[i].Id, "boom", i < 6 ? TimeSpan.Zero : TimeSpan.FromSeconds(3600)).ConfigureAwait(true);
        }

        HashSet<Guid> due = [.. all.Take(6).Select(static e => e.Id)];
        IReadOnlyList<InboundEventRecord>[] results = await Task.WhenAll(
            _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10),
            _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10)).ConfigureAwait(true);

        HashSet<Guid> idsA = [.. results[0].Select(static e => e.Id)];
        HashSet<Guid> idsB = [.. results[1].Select(static e => e.Id)];
        Assert.Empty(idsA.Intersect(idsB));
        Assert.True(due.SetEquals(idsA.Union(idsB)), "Only the due rows may be claimed, each by exactly one claimer.");
    }

    [Fact]
    public async Task ClaimInboundEvents_AfterMoreThanFiveAttempts_IsStillClaimable()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("attempts-a").ConfigureAwait(true);
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "k1", "{\"v\":99}").ConfigureAwait(true));

        for (int attempt = 1; attempt <= 7; attempt++)
        {
            InboundEventRecord one = Assert.Single(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
            Assert.Equal(attempt, one.Attempts);
            await _stores.InboundEvents.ReleaseInboundEventAsync(organization, one.Id, "boom", TimeSpan.Zero).ConfigureAwait(true);
        }

        _ = Assert.Single(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task Release_AfterProcessed_DoesNothing()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("processed-a").ConfigureAwait(true);
        InboundEventRecord first = await this.EnqueueAndClaimAsync(organization, account, "k1").ConfigureAwait(true);
        await _stores!.InboundEvents.MarkInboundEventProcessedAsync(organization, first.Id).ConfigureAwait(true);

        await _stores.InboundEvents.ReleaseInboundEventAsync(organization, first.Id, "boom", TimeSpan.FromSeconds(3600)).ConfigureAwait(true);
        await _stores.InboundEvents.DeadLetterInboundEventAsync(organization, first.Id, "boom").ConfigureAwait(true);

        Assert.True(await this.ScalarAsync<bool>($"SELECT next_attempt_at IS NULL AND dead_lettered_at IS NULL AND processed_at IS NOT NULL FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(string.Empty, await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimInboundEvents_ReturnsAccountStateOfTheEventsAccount()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("state-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("state-b").ConfigureAwait(true);
        await _stores!.Accounts.SetChannelAccountStateAsync(organizationA, accountA, ChannelAccountState.Disabled, "disconnected").ConfigureAwait(true);

        InboundEventRecord eventA = await this.EnqueueAndClaimAsync(organizationA, accountA, "k1").ConfigureAwait(true);
        InboundEventRecord eventB = await this.EnqueueAndClaimAsync(organizationB, accountB, "k1").ConfigureAwait(true);

        Assert.Equal(ChannelAccountState.Disabled, eventA.AccountState);
        Assert.Equal(ChannelAccountState.Active, eventB.AccountState);
    }

    private async Task<InboundEventRecord> EnqueueAndClaimAsync(OrganizationId organization, Guid account, string key)
    {
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, key, "{\"v\":99}").ConfigureAwait(false));
        return Assert.Single(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(false));
    }

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        Assert.Equal(accountId, saved.Id);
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
}
