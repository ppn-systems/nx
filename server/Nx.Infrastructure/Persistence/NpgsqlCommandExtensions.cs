// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// The one way a store adds a positional parameter to a statement and reads a whole result set.
/// </summary>
internal static class NpgsqlCommandExtensions
{
    /// <summary>Adds the next parameter with the type Npgsql infers from the value; null is sent as SQL NULL.</summary>
    public static void AddValue(this NpgsqlCommand command, object? value)
        => _ = command.Parameters.AddWithValue(value ?? DBNull.Value);

    /// <summary>Adds the next parameter with the type Npgsql infers from the value; null is sent as SQL NULL.</summary>
    public static void AddValue(this NpgsqlBatchCommand command, object? value)
        => _ = command.Parameters.AddWithValue(value ?? DBNull.Value);

    /// <summary>
    /// Adds the next parameter with an explicit database type, so that PostgreSQL knows it also when the value is null.
    /// </summary>
    public static void AddNullable<T>(this NpgsqlCommand command, T? value, NpgsqlDbType type)
        where T : struct
        => _ = command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = type, Value = value is { } v ? v : DBNull.Value });

    /// <summary>Runs the command and maps every row of its first result set.</summary>
    public static async Task<List<T>> ReadListAsync<T>(this NpgsqlCommand command, Func<NpgsqlDataReader, T> map, CancellationToken ct)
    {
        List<T> items = [];
        NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
