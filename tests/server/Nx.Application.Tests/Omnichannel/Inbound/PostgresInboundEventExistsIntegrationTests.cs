// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>The question a connector asks before it downloads media, under the RLS-bound runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresInboundEventExistsIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresOmnichannelTestStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _admin = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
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
        NpgsqlConnectionStringBuilder runtime = new(_postgres.GetConnectionString()) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtime);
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
    public async Task Exists_IsScopedToTheOrganizationAndTheAccount()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("exists-a").ConfigureAwait(true);
        Guid secondAccount = await this.SeedChannelAccountAsync(organization).ConfigureAwait(true);
        (OrganizationId other, Guid otherAccount) = await this.SeedAccountAsync("exists-b").ConfigureAwait(true);
        IInboundEventStore store = _stores!.InboundEvents;
        Assert.True(await store.TryEnqueueInboundEventAsync(organization, account, "msg:1", "{}").ConfigureAwait(true));

        Assert.True(await store.InboundEventExistsAsync(organization, account, "msg:1").ConfigureAwait(true));
        Assert.False(await store.InboundEventExistsAsync(organization, account, "msg:2").ConfigureAwait(true));
        Assert.False(await store.InboundEventExistsAsync(organization, secondAccount, "msg:1").ConfigureAwait(true));
        Assert.False(await store.InboundEventExistsAsync(other, otherAccount, "msg:1").ConfigureAwait(true));
        Assert.False(await store.InboundEventExistsAsync(other, account, "msg:1").ConfigureAwait(true));
    }

    [Fact]
    public async Task Exists_FindsAProcessedEventWhosePayloadWasRedacted()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("exists-redacted").ConfigureAwait(true);
        IInboundEventStore store = _stores!.InboundEvents;
        Assert.True(await store.TryEnqueueInboundEventAsync(organization, account, "msg:1", "{\"text\":\"xin chào\"}").ConfigureAwait(true));
        InboundEventRecord claimed = Assert.Single(await store.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true));
        await store.MarkInboundEventProcessedAsync(organization, claimed.Id).ConfigureAwait(true);
        Assert.Equal(1, await store.RedactProcessedInboundPayloadsAsync(organization, DateTimeOffset.UtcNow.AddDays(1), 10).ConfigureAwait(true));

        Assert.True(await store.InboundEventExistsAsync(organization, account, "msg:1").ConfigureAwait(true));
    }

    [Fact]
    public async Task Exists_ReadsTheUniqueKeyIndex()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("exists-plan").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, received_at)
            SELECT '{organization.Value}', gen_random_uuid(), '{account}', 'msg:' || n, '[]'::jsonb, now()
            FROM generate_series(1, 5000) AS n;
            ANALYZE omni_inbound_event;
            """).ConfigureAwait(true);

        List<string> plan = [];
        NpgsqlConnection connection = await _runtime!.OpenConnectionAsync().ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using (NpgsqlCommand pin = new("SELECT set_config('nx.organization_id', $1, true)", connection, transaction))
                {
                    _ = pin.Parameters.AddWithValue(organization.Value.ToString("D"));
                    _ = await pin.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                using NpgsqlCommand explain = new("EXPLAIN (COSTS OFF) " + InboundEventSql.InboundEventExists.TrimEnd().TrimEnd(';'), connection, transaction);
                _ = explain.Parameters.AddWithValue(organization.Value);
                _ = explain.Parameters.AddWithValue(account);
                _ = explain.Parameters.AddWithValue("msg:42");
                NpgsqlDataReader reader = await explain.ExecuteReaderAsync().ConfigureAwait(true);
                await using (reader.ConfigureAwait(true))
                {
                    while (await reader.ReadAsync().ConfigureAwait(true))
                    {
                        plan.Add(reader.GetString(0));
                    }
                }
            }
        }

        Assert.True(plan.Any(static line => line.Contains("using ux_omni_inbound_event_key", StringComparison.Ordinal)), string.Join('\n', plan));
    }

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return (organization, await this.SeedChannelAccountAsync(organization).ConfigureAwait(false));
    }

    private async Task<Guid> SeedChannelAccountAsync(OrganizationId organization)
    {
        Guid id = Guid.CreateVersion7();
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = id,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return saved.Id;
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(sql, connection);
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
