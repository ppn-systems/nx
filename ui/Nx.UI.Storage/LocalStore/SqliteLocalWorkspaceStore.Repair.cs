// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Nx.UI.Storage.LocalStore;

/// <content>
/// Gives back its end to a row that an earlier version stored without one: a reaction wrote 0 into the column, and the
/// payload still says when the message ends. It runs after the open with the trim, so the first screen does not wait,
/// and once for a store: a walk that was cut short starts again at the next open.
/// </content>
public sealed partial class SqliteLocalWorkspaceStore
{
    // The end of a batch of the walk over the primary key; NULL when the rest is smaller than a batch.
    private const string RepairUpToSql = "SELECT message_id FROM messages WHERE message_id > $after ORDER BY message_id LIMIT 1 OFFSET $limit - 1";

    // 2440587.5 is the Julian day of the Unix epoch.
    private const string RepairSql = """
        UPDATE messages SET expires_at_unix_ms = CAST(round((julianday(json_extract(payload, '$.ExpiresAtUtc')) - 2440587.5) * 86400000.0) AS INTEGER)
        WHERE message_id > $after AND ($upTo IS NULL OR message_id <= $upTo)
            AND expires_at_unix_ms = 0 AND json_extract(payload, '$.ExpiresAtUtc') IS NOT NULL
        """;

    // The row of the kv table that says the walk has ended.
    private const string RepairDoneKey = "repaired:message-ends";

    /// <summary>Tests only: told on the worker thread after each batch of the repair.</summary>
    internal Action? RepairBatchDone { get; set; }

    // In batches like the trim, so that other work of the store runs between them.
    private async Task RepairEndsAsync(CancellationToken ct)
    {
        bool done = await _queue.RunAsync(
            async workerCt =>
            {
                using SqliteCommand read = this.Command("SELECT 1 FROM kv WHERE key = $key");
                _ = read.Parameters.AddWithValue("$key", RepairDoneKey);
                return await read.ExecuteScalarAsync(workerCt).ConfigureAwait(false) is not null;
            },
            ct).ConfigureAwait(false);
        if (done)
        {
            return;
        }

        string? after = string.Empty;
        int repaired = 0;
        while (after is not null)
        {
            string from = after;
            (after, int changed) = await _queue.RunAsync(
                async workerCt =>
                {
                    string? upTo;
                    using (SqliteCommand bound = this.Command(RepairUpToSql))
                    {
                        _ = bound.Parameters.AddWithValue("$after", from);
                        _ = bound.Parameters.AddWithValue("$limit", TrimBatchSize);
                        upTo = await bound.ExecuteScalarAsync(workerCt).ConfigureAwait(false) as string;
                    }

                    using SqliteCommand repair = this.Command(RepairSql);
                    _ = repair.Parameters.AddWithValue("$after", from);
                    _ = repair.Parameters.AddWithValue("$upTo", (object?)upTo ?? DBNull.Value);
                    int rows = await repair.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                    this.RepairBatchDone?.Invoke();
                    return (upTo, rows);
                },
                ct).ConfigureAwait(false);
            repaired += changed;
        }

        await _queue.RunAsync(
            async workerCt =>
            {
                using SqliteCommand write = this.Command("INSERT OR REPLACE INTO kv(key, value) VALUES($key, '1')");
                _ = write.Parameters.AddWithValue("$key", RepairDoneKey);
                _ = await write.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            },
            ct).ConfigureAwait(false);

        if (repaired > 0)
        {
            // The ones that are over leave the table now, not at the next purge.
            await _queue.RunAsync(
                workerCt =>
                {
                    _nextPurgeAtUnixMs = 0;
                    return this.PurgeIfDueAsync(workerCt);
                },
                ct).ConfigureAwait(false);
        }
    }
}
