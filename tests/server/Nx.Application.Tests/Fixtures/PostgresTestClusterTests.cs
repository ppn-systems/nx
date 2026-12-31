// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Fixtures;

/// <summary>Pins the behaviour of the shared per-process PostgreSQL test cluster (template clones, empty databases, cleanup).</summary>
[Trait("Category", "Integration")]
public sealed class PostgresTestClusterTests
{
    [Fact]
    public async Task TwoClones_AreIndependent()
    {
        PostgresTestDatabase a = new(label: "clone_a");
        PostgresTestDatabase b = new(label: "clone_b");
        await a.StartAsync().ConfigureAwait(true);
        await b.StartAsync().ConfigureAwait(true);
        try
        {
            await ExecuteAsync(a.GetConnectionString(), "CREATE TABLE nx_probe(id int); INSERT INTO nx_probe VALUES (1);").ConfigureAwait(true);
            await ExecuteAsync(b.GetConnectionString(), "CREATE TABLE nx_probe(id int);").ConfigureAwait(true);

            Assert.Equal(1L, await ScalarAsync(a.GetConnectionString(), "SELECT count(*) FROM nx_probe").ConfigureAwait(true));
            Assert.Equal(0L, await ScalarAsync(b.GetConnectionString(), "SELECT count(*) FROM nx_probe").ConfigureAwait(true));
            Assert.NotEqual(a.DatabaseName, b.DatabaseName);
        }
        finally
        {
            await a.DisposeAsync().ConfigureAwait(true);
            await b.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Clone_IsMigrated_AndRuntimeRoleIsSubjectToRowLevelSecurity()
    {
        PostgresTestDatabase db = new(label: "rls");
        await db.StartAsync().ConfigureAwait(true);
        try
        {
            Assert.True(await ScalarAsync(db.GetConnectionString(), "SELECT count(*) FROM schema_migrations").ConfigureAwait(true) > 0);

            string runtime = new NpgsqlConnectionStringBuilder(db.GetConnectionString()) { Username = "nx_runtime", Password = "nx_runtime_test", Pooling = false }.ConnectionString;
            _ = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(runtime, "SELECT count(*) FROM member")).ConfigureAwait(true);
        }
        finally
        {
            await db.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task EmptyDatabase_HasNoTables()
    {
        PostgresTestDatabase db = new(empty: true, label: "empty");
        await db.StartAsync().ConfigureAwait(true);
        try
        {
            Assert.Equal(0L, await ScalarAsync(db.GetConnectionString(), "SELECT count(*) FROM pg_tables WHERE schemaname = 'public'").ConfigureAwait(true));
        }
        finally
        {
            await db.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Dispose_DropsTheDatabase()
    {
        PostgresTestDatabase db = new(label: "drop");
        await db.StartAsync().ConfigureAwait(true);
        string name = db.DatabaseName;
        string connection = db.GetConnectionString();
        string maintenance = new NpgsqlConnectionStringBuilder(connection) { Database = "postgres", Pooling = false }.ConnectionString;
        Assert.Equal(1L, await ScalarAsync(maintenance, $"SELECT count(*) FROM pg_database WHERE datname = '{name}'").ConfigureAwait(true));

        await db.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(0L, await ScalarAsync(maintenance, $"SELECT count(*) FROM pg_database WHERE datname = '{name}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task ConcurrentStarts_AllSucceed_WithDistinctNames()
    {
        PostgresTestDatabase[] dbs = [.. Enumerable.Range(0, 20).Select(static i => new PostgresTestDatabase(label: "conc" + i))];
        try
        {
            await Task.WhenAll(dbs.Select(static d => d.StartAsync())).ConfigureAwait(true);

            Assert.Equal(20, dbs.Select(static d => d.DatabaseName).Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            foreach (PostgresTestDatabase d in dbs)
            {
                await d.DisposeAsync().ConfigureAwait(true);
            }
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        NpgsqlConnection conn = new(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await using (conn.ConfigureAwait(false))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private static async Task<long> ScalarAsync(string connectionString, string sql)
    {
        NpgsqlConnection conn = new(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await using (conn.ConfigureAwait(false))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            using NpgsqlCommand cmd = new(sql, conn);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
