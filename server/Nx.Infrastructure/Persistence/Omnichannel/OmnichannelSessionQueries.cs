// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
            .OpenDeferredAsync(dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(sql);
            Add(first, organizationId.Value);
            foreach (object value in values)
            {
                Add(first, value);
            }

            bool changed = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) is not null;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
