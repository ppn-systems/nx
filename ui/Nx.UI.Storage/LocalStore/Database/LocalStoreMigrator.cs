// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>Applies schema steps from the stored <c>user_version</c> up to the latest, in one transaction.</summary>
internal static class LocalStoreMigrator
{
    internal static Task MigrateAsync(SqliteConnection connection, CancellationToken ct)
        => MigrateAsync(connection, LocalStoreSchema.Steps, ct);

    internal static async Task MigrateAsync(SqliteConnection connection, IReadOnlyList<string> steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(steps);

        long version;
        using (SqliteCommand read = connection.CreateCommand())
        {
            read.CommandText = "PRAGMA user_version";
            object? value = await read.ExecuteScalarAsync(ct).ConfigureAwait(false);
            version = value is long l ? l : 0L;
        }

        int target = steps.Count;
        if (version > target)
        {
            throw new LocalStoreSchemaTooNewException(version, target);
        }

        if (version < 0)
        {
            throw new InvalidOperationException("The local workspace database has an invalid schema version.");
        }

        if (version == target)
        {
            return;
        }

        SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
        for (int v = (int)version; v < target; v++)
        {
            using SqliteCommand ddl = connection.CreateCommand();
            ddl.Transaction = tx;
            ddl.CommandText = steps[v];
            _ = await ddl.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        using (SqliteCommand stamp = connection.CreateCommand())
        {
            stamp.Transaction = tx;
            stamp.CommandText = string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {target}");
            _ = await stamp.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }
}
