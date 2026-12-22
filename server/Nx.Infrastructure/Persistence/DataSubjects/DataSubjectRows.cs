// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>Row-reading helper shared by the data-subject stores.</summary>
internal static class DataSubjectRows
{
    internal static async Task<IReadOnlyList<T>> ReadRowsAsync<T>(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        string sql,
        Action<NpgsqlCommand> bind,
        Func<NpgsqlDataReader, T> map,
        CancellationToken ct)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
            bind(cmd);
            List<T> items = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(map(reader));
                }
            }

            return items;
        }
    }
}
