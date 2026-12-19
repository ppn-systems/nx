// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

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
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-a").ConfigureAwait(true);
        Guid id = await this.ProcessedAsync(org, account, "k1", s_old).ConfigureAwait(true);

        int redacted = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true);

        Assert.Equal(1, redacted);
        Assert.Equal("{}", await this.ScalarAsync<string>($"SELECT payload::text FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{id}';").ConfigureAwait(true));
        Assert.Equal("k1", await this.ScalarAsync<string>($"SELECT provider_event_key FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{id}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT processed_at = '2026-12-19T00:00:00Z' FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ProcessedAfterCutoff_PayloadKept()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-new").ConfigureAwait(true);
        _ = await this.ProcessedAsync(org, account, "k1", s_cutoff.AddHours(1)).ConfigureAwait(true);

        Assert.Equal(0, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(1, await this.CountPsidAsync(org).ConfigureAwait(true));
    }

    [Fact]
    public async Task UnprocessedAndDeadLettered_PayloadKept_EvenWhenOld()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-open").ConfigureAwait(true);
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(org, account, "pending", Payload()).ConfigureAwait(true));
        InboundEventRecord dead = await this.EnqueueAndClaimAsync(org, account, "dead").ConfigureAwait(true);
        await _stores.InboundEvents.DeadLetterInboundEventAsync(org, dead.Id, "poison").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_inbound_event SET received_at = '2026-01-01T00:00:00Z' WHERE organization_id = '{org.Value}';").ConfigureAwait(true);

        Assert.Equal(0, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(2, await this.CountPsidAsync(org).ConfigureAwait(true));
    }

    [Fact]
    public async Task DroppedDisabledPageEvent_IsRedacted()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-disabled").ConfigureAwait(true);
        await _stores!.Accounts.SetChannelAccountStateAsync(org, account, ChannelAccountState.Disabled, "disconnected").ConfigureAwait(true);
        Guid id = await this.ProcessedAsync(org, account, "dropped", s_old).ConfigureAwait(true);

        Assert.Equal(1, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal("{}", await this.ScalarAsync<string>($"SELECT payload::text FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND id = '{id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RedactedRow_StillDedupes()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-dedupe").ConfigureAwait(true);
        _ = await this.ProcessedAsync(org, account, "k1", s_old).ConfigureAwait(true);
        _ = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true);

        Assert.False(await _stores.InboundEvents.TryEnqueueInboundEventAsync(org, account, "k1", Payload()).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Redaction_IsIdempotent()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-idem").ConfigureAwait(true);
        _ = await this.ProcessedAsync(org, account, "k1", s_old).ConfigureAwait(true);

        Assert.Equal(1, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(0, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task LimitIsHonoured()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-limit").ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await this.ProcessedAsync(org, account, "k" + i, s_old.AddMinutes(i)).ConfigureAwait(true);
        }

        Assert.Equal(2, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 2).ConfigureAwait(true));
        Assert.Equal(1, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 2).ConfigureAwait(true));
        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 0)).ConfigureAwait(true);
    }

    [Fact]
    public async Task OtherOrganization_IsNotTouched()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("redact-iso-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid accountB) = await this.SeedAccountAsync("redact-iso-b").ConfigureAwait(true);
        _ = await this.ProcessedAsync(orgA, accountA, "k1", s_old).ConfigureAwait(true);
        _ = await this.ProcessedAsync(orgB, accountB, "k1", s_old).ConfigureAwait(true);

        Assert.Equal(1, await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(orgA, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(1, await this.CountPsidAsync(orgB).ConfigureAwait(true));
        Assert.Equal(0, await this.CountPsidAsync(orgA).ConfigureAwait(true));

        Assert.Equal(1, await _stores.InboundEvents.RedactProcessedInboundPayloadsAsync(orgB, s_cutoff, 10).ConfigureAwait(true));
        Assert.Equal(0, await this.CountPsidAsync(orgB).ConfigureAwait(true));
    }

    [Fact]
    public async Task NoPsidRemainsInTable()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-psid").ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await this.ProcessedAsync(org, account, "k" + i, s_old).ConfigureAwait(true);
        }

        _ = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true);

        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND payload::text LIKE '%{Psid}%';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimStillIgnoresRedactedRows()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("redact-claim").ConfigureAwait(true);
        _ = await this.ProcessedAsync(org, account, "k1", s_old).ConfigureAwait(true);
        _ = await _stores!.InboundEvents.RedactProcessedInboundPayloadsAsync(org, s_cutoff, 10).ConfigureAwait(true);

        Assert.Empty(await _stores.InboundEvents.ClaimInboundEventsAsync(org, 10).ConfigureAwait(true));
    }

    private static string Payload() => "{\"Psid\":\"" + Psid + "\",\"Text\":\"xin chào\"}";

    private async Task<Guid> ProcessedAsync(OrganizationId org, Guid account, string key, DateTimeOffset processedAt)
    {
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(org, account, key, Payload()).ConfigureAwait(false));
        IReadOnlyList<InboundEventRecord> claimed = await _stores.InboundEvents.ClaimInboundEventsAsync(org, 100).ConfigureAwait(false);
        InboundEventRecord record = claimed.Single(e => e.ProviderEventKey == key);
        await _stores.InboundEvents.MarkInboundEventProcessedAsync(org, record.Id).ConfigureAwait(false);
        await this.ExecAsync($"UPDATE omni_inbound_event SET processed_at = '{processedAt:yyyy-MM-ddTHH:mm:ssZ}' WHERE organization_id = '{org.Value}' AND id = '{record.Id}';").ConfigureAwait(false);
        return record.Id;
    }

    private Task<long> CountPsidAsync(OrganizationId org)
        => this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND payload::text LIKE '%{Psid}%';");

    private async Task<InboundEventRecord> EnqueueAndClaimAsync(OrganizationId org, Guid account, string key)
    {
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(org, account, key, Payload()).ConfigureAwait(false));
        return (await _stores.InboundEvents.ClaimInboundEventsAsync(org, 100).ConfigureAwait(false)).Single(e => e.ProviderEventKey == key);
    }

    private async Task<(OrganizationId Org, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        Assert.Equal(accountId, saved.Id);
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
}
