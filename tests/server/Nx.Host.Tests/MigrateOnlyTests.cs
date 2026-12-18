// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Host.Tests;

public sealed class MigrateOnlyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingConnectionString_ExitsNonZero_WithoutStartingServer(string? connectionString)
    {
        HostOptions options = new() { MigrateOnly = true, PostgresConnectionString = connectionString };

        int exitCode = await Program.RunMigrateOnlyAsync(options, NullLogger.Instance, default);

        Assert.NotEqual(0, exitCode);
    }

    [Fact]
    public async Task MigrationFailure_ExitsNonZero()
    {
        HostOptions options = new()
        {
            MigrateOnly = true,
            PostgresConnectionString = "Host=127.0.0.1;Port=1;Database=nx;Username=nx;Password=x;Timeout=1;Command Timeout=1",
        };

        int exitCode = await Program.RunMigrateOnlyAsync(options, NullLogger.Instance, default);

        Assert.NotEqual(0, exitCode);
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Success_ExitsZero_AndAppliesMigrations()
    {
        PostgreSqlContainer postgres = new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build();
        await postgres.StartAsync();
        try
        {
            HostOptions options = new() { MigrateOnly = true, PostgresConnectionString = postgres.GetConnectionString() };

            int exitCode = await Program.RunMigrateOnlyAsync(options, NullLogger.Instance, default);

            Assert.Equal(0, exitCode);
            NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(postgres.GetConnectionString());
            await using (dataSource)
            {
                NpgsqlCommand cmd = dataSource.CreateCommand("SELECT count(*) FROM schema_migrations;");
                await using (cmd)
                {
                    Assert.True((long)(await cmd.ExecuteScalarAsync())! > 0);
                }
            }
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }
}
