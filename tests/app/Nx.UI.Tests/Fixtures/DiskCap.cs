// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Nx.UI.Storage.LocalStore;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// A full disk for a real store: its database may not grow, so a write that needs a new page fails with
/// <c>SQLITE_FULL</c>. Call only while the store has no work queued.
/// </summary>
internal static class DiskCap
{
    public static void Fill(SqliteLocalWorkspaceStore store)
    {
        SqliteConnection connection = Connection(store);
        _ = Run(connection, "VACUUM");
        long pages = Run(connection, "PRAGMA page_count");
        _ = Run(connection, "PRAGMA max_page_count = " + pages.ToString(CultureInfo.InvariantCulture));
    }

    public static void Free(SqliteLocalWorkspaceStore store) => _ = Run(Connection(store), "PRAGMA max_page_count = 1000000000");

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_connection")]
    private static extern ref SqliteConnection Connection(SqliteLocalWorkspaceStore store);

    private static long Run(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() is long value ? value : 0;
    }
}
