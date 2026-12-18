// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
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
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    internal PostgresOmnichannelStore Store { get; private set; } = null!;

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
        this.Store = new PostgresOmnichannelStore(_runtime);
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
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', 'zalo-{org.Value:N}', 'Zalo test', 1);").ConfigureAwait(false);
        return org;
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
