// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Nx.UI.Storage.LocalStore;

/// <content>
/// Gives back its end to a row that an earlier version stored without one: a reaction wrote 0 into the column, and the
/// payload still says when the message ends. It runs after the open with the trim, so the first screen does not wait.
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

    // In batches like the trim, so that other work of the store runs between them.
    private async Task RepairEndsAsync(CancellationToken ct)
    {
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
                    return (upTo, await repair.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false));
                },
                ct).ConfigureAwait(false);
            repaired += changed;
        }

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
