// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Fixtures;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.FollowUps;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.FollowUps;

/// <summary>Pins the round trip of the list that the Host reads for every organization every few seconds.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresFollowUpStoreRoundTripIntegrationTests
{
    [Fact]
    public async Task ListDue_CostsOneRoundTrip()
    {
        PostgresTestDatabase postgres = new();
        await postgres.StartAsync().ConfigureAwait(true);
        try
        {
            NpgsqlConnectionStringBuilder upstream = new(postgres.GetConnectionString());
            PgTurnCountingRelay relay = new(upstream.Host!, upstream.Port);
            await using (relay.ConfigureAwait(true))
            {
                relay.Start();
                NpgsqlConnectionStringBuilder relayed = new(upstream.ConnectionString)
                {
                    Host = "127.0.0.1",
                    Port = relay.Port,
                    SslMode = SslMode.Disable,
                    MaxPoolSize = 1,
                };
                NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(relayed.ConnectionString);
                await using (dataSource.ConfigureAwait(true))
                {
                    PostgresFollowUpStore store = new(dataSource);
                    OrganizationId organization = OrganizationId.NewVersion7();
                    _ = await store.ListDueAsync(organization, DateTimeOffset.UtcNow, null, 10).ConfigureAwait(true);
                    relay.Reset();

                    _ = await store.ListDueAsync(organization, DateTimeOffset.UtcNow, null, 10).ConfigureAwait(true);

                    Assert.Equal(1, relay.Turns);
                }
            }
        }
        finally
        {
            await postgres.DisposeAsync().ConfigureAwait(true);
        }
    }
}
