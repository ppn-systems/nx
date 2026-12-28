// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.LocalStore;

/// <content>Deletion of expired messages.</content>
public sealed partial class SqliteLocalWorkspaceStore
{
    /// <summary>
    /// Deletes one batch (at most 5000) of expired messages and their <c>saved_attachments</c> rows.
    /// The predicate is identical to the one <see cref="LoadMessagesAsync"/> hides rows with. It never deletes files
    /// and never changes <c>room_sync_state</c>.
    /// </summary>
    internal static async Task<int> PurgeExpiredAsync(SqliteConnection connection, long nowUnixMs, CancellationToken ct)
    {
        SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);

        async Task<int> RunAsync(string sql, bool bind)
        {
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            if (bind)
            {
                _ = cmd.Parameters.AddWithValue("$now", nowUnixMs);
                _ = cmd.Parameters.AddWithValue("$limit", PurgeBatchSize);
            }

            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        _ = await RunAsync("CREATE TEMP TABLE IF NOT EXISTS purge_ids(message_id TEXT PRIMARY KEY) WITHOUT ROWID", false).ConfigureAwait(false);
        _ = await RunAsync("DELETE FROM purge_ids", false).ConfigureAwait(false);
        _ = await RunAsync("INSERT INTO purge_ids " + ExpiredIdsSql, true).ConfigureAwait(false);
        _ = await RunAsync("DELETE FROM saved_attachments WHERE message_id IN (SELECT message_id FROM purge_ids)", false).ConfigureAwait(false);
        int deleted = await RunAsync("DELETE FROM messages WHERE message_id IN (SELECT message_id FROM purge_ids)", false).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return deleted;
    }

    private async Task PurgeIfDueAsync(CancellationToken ct)
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        if (now < _nextPurgeAtUnixMs)
        {
            return;
        }

        try
        {
            int deleted = await PurgeExpiredAsync(_connection, now, ct).ConfigureAwait(false);
            List<ConversationRoomItem> rooms = await this.ReadRoomsAsync(ct).ConfigureAwait(false);
            await this.ScrubExpiredRoomsAsync(rooms, _time.GetUtcNow(), ct).ConfigureAwait(false);
            _nextPurgeAtUnixMs = deleted >= PurgeBatchSize ? now : now + (long)s_purgeInterval.TotalMilliseconds;
        }
        catch (SqliteException ex)
        {
            this.NoteDamage(ex);
            // A failed purge never fails the caller's committed write.
        }
    }
}
