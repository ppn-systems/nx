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
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>Redaction of processed inbound payloads to <c>{}</c> (PostgreSQL, forced RLS, explicit cutoffs).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelInboundPayloadRedactionIntegrationTests : IAsyncLifetime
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

    private const string Psid = "PSID-7766554433";
    private static readonly DateTimeOffset s_old = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_cutoff = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ProcessedBeforeCutoff_PayloadBecomesEmptyObject_KeyAndProcessedAtKept()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-a").ConfigureAwait(true);
        Guid id = await this.ProcessedAsync(organization, account, "k1", s_old).ConfigureAwait(true);

        int redacted = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true);

        Assert.Equal(1, redacted);
        Assert.Equal("{}", await this.ScalarAsync<string>($"SELECT payload::text FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{id}';").ConfigureAwait(true));
        Assert.Equal("k1", await this.ScalarAsync<string>($"SELECT provider_event_key FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{id}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT processed_at = '2026-12-19T00:00:00Z' FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ProcessedAfterCutoff_PayloadKept()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-new").ConfigureAwait(true);
        _ = await this.ProcessedAsync(organization, account, "k1", s_cutoff.AddHours(1)).ConfigureAwait(true);

        Assert.Equal(0, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(1, await this.CountPsidAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task UnprocessedAndDeadLettered_PayloadKept_EvenWhenOld()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-open").ConfigureAwait(true);
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "pending", Payload()).ConfigureAwait(true));
        InboundEventRecord dead = await this.EnqueueAndClaimAsync(organization, account, "dead").ConfigureAwait(true);
        await _stores.InboundEvents.DeadLetterInboundEventAsync(organization, dead.Id, "poison").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_inbound_event SET received_at = '2026-01-01T00:00:00Z' WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);

        Assert.Equal(0, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(2, await this.CountPsidAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task DroppedDisabledPageEvent_IsRedacted()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-disabled").ConfigureAwait(true);
        await _stores!.Accounts.SetChannelAccountStateAsync(organization, account, ChannelAccountState.Disabled, "disconnected").ConfigureAwait(true);
        Guid id = await this.ProcessedAsync(organization, account, "dropped", s_old).ConfigureAwait(true);

        Assert.Equal(1, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal("{}", await this.ScalarAsync<string>($"SELECT payload::text FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND id = '{id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RedactedRow_StillDedupes()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-dedupe").ConfigureAwait(true);
        _ = await this.ProcessedAsync(organization, account, "k1", s_old).ConfigureAwait(true);
        _ = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true);

        Assert.False(await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "k1", Payload()).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Redaction_IsIdempotent()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-idem").ConfigureAwait(true);
        _ = await this.ProcessedAsync(organization, account, "k1", s_old).ConfigureAwait(true);

        Assert.Equal(1, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(0, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task LimitIsHonoured()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-limit").ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await this.ProcessedAsync(organization, account, "k" + i, s_old.AddMinutes(i)).ConfigureAwait(true);
        }

        Assert.Equal(2, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 2).ConfigureAwait(true));
        Assert.Equal(1, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 2).ConfigureAwait(true));
        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 0)).ConfigureAwait(true);
    }

    [Fact]
    public async Task OtherOrganization_IsNotTouched()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("redact-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("redact-iso-b").ConfigureAwait(true);
        _ = await this.ProcessedAsync(organizationA, accountA, "k1", s_old).ConfigureAwait(true);
        _ = await this.ProcessedAsync(organizationB, accountB, "k1", s_old).ConfigureAwait(true);

        Assert.Equal(1, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organizationA, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(1, await this.CountPsidAsync(organizationB).ConfigureAwait(true));
        Assert.Equal(0, await this.CountPsidAsync(organizationA).ConfigureAwait(true));

        Assert.Equal(1, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(organizationB, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(0, await this.CountPsidAsync(organizationB).ConfigureAwait(true));
    }

    [Fact]
    public async Task NoPsidRemainsInTable()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-psid").ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await this.ProcessedAsync(organization, account, "k" + i, s_old).ConfigureAwait(true);
        }

        _ = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true);

        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND payload::text LIKE '%{Psid}%';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimStillIgnoresRedactedRows()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact-claim").ConfigureAwait(true);
        _ = await this.ProcessedAsync(organization, account, "k1", s_old).ConfigureAwait(true);
        _ = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true);

        Assert.Empty(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeadLettered_JustBeforeTheLimitKept_JustAfterEmptied_ErrorCodeKeyAndCountUnchanged()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("dead-limit").ConfigureAwait(true);
        Guid before = await this.DeadLetteredAsync(organization, account, "before", s_cutoff.AddSeconds(1)).ConfigureAwait(true);
        Guid after = await this.DeadLetteredAsync(organization, account, "after", s_cutoff.AddSeconds(-1)).ConfigureAwait(true);

        Assert.Equal(1, await _stores!.InboundEvents.RedactDeadLetteredInboundPayloadsAsync(organization, s_cutoff, 10).ConfigureAwait(true));

        Assert.Contains(Psid, await this.ColumnAsync(before, "payload::text").ConfigureAwait(true), StringComparison.Ordinal);
        Assert.Equal("{}", await this.ColumnAsync(after, "payload::text").ConfigureAwait(true));
        Assert.Equal("after", await this.ColumnAsync(after, "provider_event_key").ConfigureAwait(true));
        Assert.Equal("poison", await this.ColumnAsync(after, "last_error").ConfigureAwait(true));
        Assert.Equal(2, await _stores.InboundEvents.CountDeadLetteredInboundEventsAsync(organization).ConfigureAwait(true));
        Assert.False(await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "after", Payload()).ConfigureAwait(true));
        Assert.Empty(await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeadLettered_LimitIsHonoured_AndEmptiedRowsAreNotFoundAgain()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("dead-batch").ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await this.DeadLetteredAsync(organization, account, "k" + i, s_old.AddMinutes(i)).ConfigureAwait(true);
        }

        Assert.Equal(2, await _stores!.InboundEvents.RedactDeadLetteredInboundPayloadsAsync(organization, s_cutoff, 2).ConfigureAwait(true));
        Assert.Equal(1, await _stores.InboundEvents.RedactDeadLetteredInboundPayloadsAsync(organization, s_cutoff, 2).ConfigureAwait(true));
        Assert.Equal(0, await _stores.InboundEvents.RedactDeadLetteredInboundPayloadsAsync(organization, s_cutoff, 2).ConfigureAwait(true));
        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _stores.InboundEvents.RedactDeadLetteredInboundPayloadsAsync(organization, s_cutoff, 0)).ConfigureAwait(true);
    }

    [Fact]
    public async Task DeadLettered_LegalHoldKeepsThePayload_AndAnotherOrganizationIsUntouched()
    {
        (OrganizationId held, Guid heldAccount) = await this.SeedAccountAsync("dead-held").ConfigureAwait(true);
        (OrganizationId other, Guid otherAccount) = await this.SeedAccountAsync("dead-other").ConfigureAwait(true);
        _ = await this.DeadLetteredAsync(held, heldAccount, "k1", s_old).ConfigureAwait(true);
        _ = await this.DeadLetteredAsync(other, otherAccount, "k1", s_old).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{held.Value}';").ConfigureAwait(true);

        Assert.Equal(0, await _stores!.InboundEvents.RedactDeadLetteredInboundPayloadsAsync(held, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(1, await this.CountPsidAsync(held).ConfigureAwait(true));
        Assert.Equal(1, await this.CountPsidAsync(other).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE organization SET legal_hold = false WHERE id = '{held.Value}';").ConfigureAwait(true);

        Assert.Equal(1, await _stores.InboundEvents.RedactDeadLetteredInboundPayloadsAsync(held, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(0, await this.CountPsidAsync(held).ConfigureAwait(true));
        Assert.Equal(1, await this.CountPsidAsync(other).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeadLettered_PlanUsesThePartialIndexOfDeadLetteredEvents()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("dead-plan").ConfigureAwait(true);
        await this.ExecAsync(
            $$"""
            INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, processed_at, dead_lettered_at)
            SELECT '{{organization.Value}}', gen_random_uuid(), '{{account}}', 'k' || i, '{}'::jsonb,
                   CASE WHEN i > 20 THEN now() END, CASE WHEN i <= 20 THEN now() - interval '30 days' END
            FROM generate_series(1, 5000) AS i;
            ANALYZE omni_inbound_event;
            """).ConfigureAwait(true);

        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand explain = new("EXPLAIN (FORMAT JSON) " + InboundEventSql.RedactDeadLetteredInboundEventPayloads.TrimEnd().TrimEnd(';'), conn);
            _ = explain.Parameters.AddWithValue(organization.Value);
            _ = explain.Parameters.AddWithValue(s_cutoff);
            _ = explain.Parameters.AddWithValue(500);
            string plan = (string)(await explain.ExecuteScalarAsync().ConfigureAwait(true))!;

            Assert.Contains("ix_omni_inbound_event_dead", plan, StringComparison.Ordinal);
        }
    }

    private async Task<Guid> DeadLetteredAsync(OrganizationId organization, Guid account, string key, DateTimeOffset deadLetteredAt)
    {
        InboundEventRecord record = await this.EnqueueAndClaimAsync(organization, account, key).ConfigureAwait(false);
        await _stores!.InboundEvents.DeadLetterInboundEventAsync(organization, record.Id, "poison").ConfigureAwait(false);
        await this.ExecAsync($"UPDATE omni_inbound_event SET dead_lettered_at = '{deadLetteredAt:yyyy-MM-ddTHH:mm:ssZ}' WHERE organization_id = '{organization.Value}' AND id = '{record.Id}';").ConfigureAwait(false);
        return record.Id;
    }

    private Task<string> ColumnAsync(Guid eventId, string column)
        => this.ScalarAsync<string>($"SELECT {column} FROM omni_inbound_event WHERE id = '{eventId}';");

    private static string Payload() => "{\"Psid\":\"" + Psid + "\",\"Text\":\"xin chào\"}";

    private async Task<Guid> ProcessedAsync(OrganizationId organization, Guid account, string key, DateTimeOffset processedAt)
    {
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, key, Payload()).ConfigureAwait(false));
        IReadOnlyList<InboundEventRecord> claimed = await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 100).ConfigureAwait(false);
        InboundEventRecord record = claimed.Single(e => e.ProviderEventKey == key);
        await _stores.InboundEvents.MarkInboundEventProcessedAsync(organization, record.Id).ConfigureAwait(false);
        await this.ExecAsync($"UPDATE omni_inbound_event SET processed_at = '{processedAt:yyyy-MM-ddTHH:mm:ssZ}' WHERE organization_id = '{organization.Value}' AND id = '{record.Id}';").ConfigureAwait(false);
        return record.Id;
    }

    private Task<long> CountPsidAsync(OrganizationId organization)
        => this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND payload::text LIKE '%{Psid}%';");

    private async Task<InboundEventRecord> EnqueueAndClaimAsync(OrganizationId organization, Guid account, string key)
    {
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, key, Payload()).ConfigureAwait(false));
        return (await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 100).ConfigureAwait(false)).Single(e => e.ProviderEventKey == key);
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
