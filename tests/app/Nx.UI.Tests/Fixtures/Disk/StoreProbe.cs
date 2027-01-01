// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Database;
using Nalix.Database.Abstractions.Primitives;
using Nalix.Database.Abstractions.Schema;
using Nalix.Database.Subscriptions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Tests.Fixtures.Disk;

/// <summary>
/// Looks into and spoils an open store. Everything runs on the store's own queue: after what is queued there, and alone
/// on the engine.
/// </summary>
internal static class StoreProbe
{
    public static Task QueuedAsync(DiskLocalWorkspaceStore store, Action step)
        => Queue(store).RunAsync(
            stop =>
            {
                step();
                return Task.CompletedTask;
            },
            CancellationToken.None);

    public static Task WriteAsync(DiskLocalWorkspaceStore store, Action<StoreWrite> body)
        => QueuedAsync(store, () => _ = Source(store)!.Data.ExecuteTransaction(tx => body(new StoreWrite(tx))));

    /// <summary>Every row of one table.</summary>
    public static async Task<List<TRow>> RowsAsync<TRow>(DiskLocalWorkspaceStore store)
        where TRow : struct, IKeyedTableRow<TRow, Guid>
    {
        List<TRow> rows = [];
        await QueuedAsync(store, () => _ = Source(store)!.Data.Read(snapshot =>
        {
            foreach (TRow row in snapshot.Scan<TRow>())
            {
                rows.Add(row);
            }

            return rows.Count;
        })).ConfigureAwait(false);
        return rows;
    }

    /// <summary>
    /// Adds to <paramref name="counter"/>, from now on, each row of one table that a commit inserts or changes, and with
    /// <paramref name="deletes"/> each row it deletes.
    /// </summary>
    public static Task CountAsync<TRow>(DiskLocalWorkspaceStore store, RowCounter counter, bool deletes = false)
        where TRow : struct, ITableRow<TRow>
        => QueuedAsync(store, () => _ = Source(store)!.Data.Subscriptions.Subscribe<TRow>(
            (_, changes) =>
            {
                foreach (RowChange<TRow> change in changes)
                {
                    if (deletes || change.Action != ChangeAction.Delete)
                    {
                        counter.Count++;
                    }
                }
            }));

    /// <summary>Takes the engine from under the store: every later read and write fails.</summary>
    public static Task UnplugAsync(DiskLocalWorkspaceStore store)
        => QueuedAsync(store, () =>
        {
            Source(store)!.Dispose();
            Source(store) = null;
        });

    /// <summary>The engine itself, for a test that looks at it while nothing else runs on the store.</summary>
    public static DatabaseDataSource Engine(DiskLocalWorkspaceStore store) => Source(store)!.Data;

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_source")]
    private static extern ref StoreSource? Source(DiskLocalWorkspaceStore store);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_queue")]
    private static extern ref LocalStoreRunner Queue(DiskLocalWorkspaceStore store);

    internal sealed class RowCounter
    {
        public long Count { get; set; }
    }
}
