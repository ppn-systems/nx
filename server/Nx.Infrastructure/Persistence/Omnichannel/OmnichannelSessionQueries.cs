// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Shared transaction-scoped statement helper of the omnichannel stores.</summary>
internal static class OmnichannelSessionQueries
{
    // Runs a single-statement update whose first parameter is the organization; the remaining values follow in order.
    internal static async Task<bool> ExecuteFlagAsync(NpgsqlDataSource dataSource, string sql, OrganizationId organizationId, CancellationToken ct, params object[] values)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            foreach (object value in values)
            {
                Add(cmd, value);
            }

            bool changed = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
