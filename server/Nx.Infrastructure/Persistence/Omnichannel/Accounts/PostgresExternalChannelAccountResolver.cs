// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// PostgreSQL implementation of <see cref="IExternalChannelAccountResolver"/> reading the cross-organization registry.
/// </summary>
public sealed class PostgresExternalChannelAccountResolver : IExternalChannelAccountResolver
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresExternalChannelAccountResolver"/>.</summary>
    public PostgresExternalChannelAccountResolver(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<(OrganizationId OrganizationId, Guid ChannelAccountId)?> FindAsync(
        ChannelKind kind,
        string externalAccountUid,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalAccountUid);

        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ExternalChannelAccountSql.FindByExternalUid, connection);
            Add(cmd, (short)kind);
            Add(cmd, externalAccountUid);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return (new OrganizationId(reader.GetGuid(1)), reader.GetGuid(0));
            }
        }
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
