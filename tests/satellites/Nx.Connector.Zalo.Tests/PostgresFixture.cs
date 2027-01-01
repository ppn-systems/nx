// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Connector.Zalo.Tests;

[CollectionDefinition(Name)]
public sealed class PostgresTestGroup : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}

/// <summary>One PostgreSQL container, migrated from zero, with the row-level-security runtime role the connector uses.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:18-alpine")
        .Build();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    internal PostgresChannelRegistryStore Registry { get; private set; } = null!;

    internal PostgresChannelAccountStore Accounts { get; private set; } = null!;

    internal PostgresConnectorCommandStore Commands { get; private set; } = null!;

    internal PostgresInboundEventStore InboundEvents { get; private set; } = null!;

    internal PostgresInboundMessageStore InboundMessages { get; private set; } = null!;

    internal PostgresConversationStore Conversations { get; private set; } = null!;

    internal PostgresOutboundJobStore OutboundJobs { get; private set; } = null!;

    internal PostgresReactionJobStore MessageActions { get; private set; } = null!;

    internal PostgresChannelMessageStateStore MessageStates { get; private set; } = null!;

    internal PostgresMediaObjectStore Media { get; private set; } = null!;

    internal PostgresContactAvatarStore ContactAvatars { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnection = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnection);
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

        NpgsqlConnectionStringBuilder runtime = new(adminConnection) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        this.Registry = new PostgresChannelRegistryStore(_runtime);
        this.Accounts = new PostgresChannelAccountStore(_runtime);
        this.Commands = new PostgresConnectorCommandStore(_runtime);
        this.InboundEvents = new PostgresInboundEventStore(_runtime);
        this.InboundMessages = new PostgresInboundMessageStore(_runtime);
        this.Conversations = new PostgresConversationStore(_runtime);
        this.OutboundJobs = new PostgresOutboundJobStore(_runtime);
        this.MessageActions = new PostgresReactionJobStore(_runtime);
        this.MessageStates = new PostgresChannelMessageStateStore(_runtime);
        this.Media = new PostgresMediaObjectStore(_runtime);
        this.ContactAvatars = new PostgresContactAvatarStore(_runtime);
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

    internal async Task<OrganizationId> SeedOrganizationAsync()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', 'zalo-{organization.Value:N}', 'Zalo test', 1);").ConfigureAwait(false);
        return organization;
    }

    internal async Task ExecAsync(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    internal async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
