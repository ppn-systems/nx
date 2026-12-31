// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// PostgreSQL implementation of <see cref="IChannelRegistryStore"/> for the cross-organization channel registry, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresChannelRegistryStore : IChannelRegistryStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelRegistryStore"/>.</summary>
    public PostgresChannelRegistryStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)>> ListRegisteredChannelAccountsAsync(
        ChannelKind kind,
        CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChannelRegistrySql.ListRegisteredChannelAccounts, connection);
            Add(cmd, (short)kind);

            List<(OrganizationId OrganizationId, Guid ChannelAccountId)> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add((new OrganizationId(reader.GetGuid(1)), reader.GetGuid(0)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChannelRegistrySql.ListOrganizationIds, connection);

            List<OrganizationId> ids = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    ids.Add(new OrganizationId(reader.GetGuid(0)));
                }
            }

            return ids;
        }
    }
    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
