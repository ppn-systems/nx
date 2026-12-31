// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class PostgresDataSourceFactoryIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new(empty: true, label: "jit");

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Create_Connection_HasJitOff()
    {
        using NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        using NpgsqlCommand show = dataSource.CreateCommand("SHOW jit");

        Assert.Equal("off", await show.ExecuteScalarAsync().ConfigureAwait(true));
    }
}
