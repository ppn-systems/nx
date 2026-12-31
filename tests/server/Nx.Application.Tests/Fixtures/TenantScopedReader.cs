// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;

namespace Nx.Application.Tests.Fixtures;

/// <summary>
/// Test-only reader that runs SQL as the tenant-pinned runtime role (Row Level Security applies),
/// so tests can observe persisted rows without a production port method.
/// </summary>
internal static class TenantScopedReader
{
    internal static async Task<IReadOnlyList<T>> QueryAsync<T>(
        NpgsqlDataSource runtime,
        OrganizationId organization,
        string sql,
        Func<NpgsqlDataReader, T> map,
        params object[] args)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(runtime, organization).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(sql, session.Connection, session.Transaction);
            foreach (object arg in args)
            {
                _ = command.Parameters.AddWithValue(arg);
            }

            List<T> rows = [];
            NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    rows.Add(map(reader));
                }
            }

            return rows;
        }
    }
}
