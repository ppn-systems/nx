// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Storage.LocalStore;

namespace Nx.UI.Tests.Fixtures.Disk;

/// <summary>
/// A full disk for a real store: its database may not grow, so a write that needs a new page fails with
/// <c>SQLITE_FULL</c>. Every statement runs on the store's work queue: after what is queued there, and alone on the
/// connection, which is not safe to use from two threads.
/// </summary>
internal static class DiskCap
{
    public static Task FillAsync(SqliteLocalWorkspaceStore store)
        => Queue(store).RunAsync(
            stop =>
            {
                SqliteConnection connection = Connection(store);
                _ = Run(connection, "VACUUM");
                long pages = Run(connection, "PRAGMA page_count");
                _ = Run(connection, "PRAGMA max_page_count = " + pages.ToString(CultureInfo.InvariantCulture));
                return Task.CompletedTask;
            },
            CancellationToken.None);

    public static Task FreeAsync(SqliteLocalWorkspaceStore store)
        => Queue(store).RunAsync(
            stop =>
            {
                _ = Run(Connection(store), "PRAGMA max_page_count = 1000000000");
                return Task.CompletedTask;
            },
            CancellationToken.None);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_connection")]
    private static extern ref SqliteConnection Connection(SqliteLocalWorkspaceStore store);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_queue")]
    private static extern ref LocalStoreWorkQueue Queue(SqliteLocalWorkspaceStore store);

    private static long Run(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() is long value ? value : 0;
    }
}
