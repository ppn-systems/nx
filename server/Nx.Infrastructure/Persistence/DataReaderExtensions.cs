// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Shared nullable column readers for <see cref="NpgsqlDataReader"/>.
/// </summary>
internal static class DataReaderExtensions
{
    public static async ValueTask<Guid?> ReadNullableGuidAsync(
        this NpgsqlDataReader reader,
        int ordinal,
        CancellationToken ct)
        => await reader.IsDBNullAsync(ordinal, ct).ConfigureAwait(false)
            ? null
            : reader.GetGuid(ordinal);

    public static async ValueTask<string?> ReadNullableStringAsync(
        this NpgsqlDataReader reader,
        int ordinal,
        CancellationToken ct)
        => await reader.IsDBNullAsync(ordinal, ct).ConfigureAwait(false)
            ? null
            : reader.GetString(ordinal);

    public static async ValueTask<DateTimeOffset?> ReadNullableDateTimeOffsetAsync(
        this NpgsqlDataReader reader,
        int ordinal,
        CancellationToken ct)
        => await reader.IsDBNullAsync(ordinal, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(ordinal, ct).ConfigureAwait(false);
}
