// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Nx.UI.Storage.LocalStore;

/// <content>
/// The device keeps the newest messages of a room, not all of them. A store trims once, some seconds after it opened,
/// and does not trim again while the app runs on: a room on screen may show rows that a later trim would remove, and a
/// sync asks about hidden messages only down to the oldest stored row. So an old row that comes back afterwards (a sync
/// or a push brings a change to it) stands alone below the kept block until the next open's trim. The file does not get
/// smaller: its free pages are used again.
/// </content>
public sealed partial class SqliteLocalWorkspaceStore
{
    /// <summary>
    /// The confirmed rows (<c>room_seq</c> above 0) a trim leaves in a room. It must stay well above the number of rows
    /// the app reads of a room (<c>RoomSyncSessionService.CachedMessageLimit</c>), so that no row it shows is trimmed.
    /// </summary>
    internal const int RetainedMessagesPerRoom = 400;

    /// <summary>The most rows one transaction of a trim removes: other work of the store waits for at most that.</summary>
    internal const int TrimBatchSize = 500;

    /// <summary>How long after the open a trim starts, so that the reads of a start go first.</summary>
    internal static readonly TimeSpan TrimDelay = TimeSpan.FromSeconds(5);

    /// <summary>The rooms that may hold more than a trim leaves; answered from <c>ix_messages_room_seq</c> alone.</summary>
    internal const string TrimRoomsSql = "SELECT room_id FROM messages WHERE room_seq > 0 GROUP BY room_id HAVING count(*) > $keep";

    /// <summary>The oldest sequence a room keeps: that of its newest unexpired rows, counted from the top.</summary>
    internal const string TrimFloorSql = """
        SELECT room_seq FROM messages
        WHERE room_id = $room AND room_seq > 0 AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
        ORDER BY room_seq DESC LIMIT 1 OFFSET $keep - 1
        """;

    /// <summary>
    /// One batch of the rows below the floor, the oldest first, so that a trim cut short leaves the newer rows in one
    /// block. An expired row is left to the purge, which has its own rules.
    /// </summary>
    internal const string TrimIdsSql = """
        SELECT message_id FROM messages
        WHERE room_id = $room AND room_seq > 0 AND room_seq < $floor AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
        ORDER BY room_seq LIMIT $limit
        """;

    private readonly CancellationTokenSource _trimStop = new();

    /// <summary>The trim of this open; it completes without an error also when it ended early.</summary>
    internal Task Trimming { get; private set; } = Task.CompletedTask;

    /// <summary>Tests only: told on the worker thread, after each committed batch, how many rows it removed.</summary>
    internal Action<int>? TrimBatchDone { get; set; }

    // Each batch is queued only when the one before it is done, so whatever was queued meanwhile runs first.
    private async Task TrimAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TrimDelay, _time, ct).ConfigureAwait(false);

            // Before the trim, which leaves expired rows to the purge.
            await this.RepairEndsAsync(ct).ConfigureAwait(false);
            Queue<string> rooms = await _queue.RunAsync(this.ReadTrimRoomsAsync, ct).ConfigureAwait(false);
            while (rooms.Count > 0)
            {
                string room = rooms.Peek();
                int removed = await _queue.RunAsync(workerCt => this.TrimBatchAsync(room, workerCt), ct).ConfigureAwait(false);
                if (removed < TrimBatchSize)
                {
                    _ = rooms.Dequeue();
                }
            }
        }
        catch (Exception ex) when (ex is SqliteException or OperationCanceledException or ObjectDisposedException)
        {
            // Nobody waits for a trim: the store closes, or the disk does not take the write. The next open goes on.
        }
    }

    private async Task<Queue<string>> ReadTrimRoomsAsync(CancellationToken ct)
    {
        Queue<string> rooms = new();
        using SqliteCommand cmd = this.Command(TrimRoomsSql);
        _ = cmd.Parameters.AddWithValue("$keep", RetainedMessagesPerRoom);
        using SqliteDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rooms.Enqueue(reader.GetString(0));
        }

        return rooms;
    }

    // Removes rows only: the cursor, the room and its preview, the draft and the kept messages stay as they are.
    private async Task<int> TrimBatchAsync(string roomId, CancellationToken ct)
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        SqliteTransaction tx = await this.BeginAsync(ct).ConfigureAwait(false);
        await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);

        long floor;
        using (SqliteCommand read = this.Command(TrimFloorSql, tx))
        {
            _ = read.Parameters.AddWithValue("$room", roomId);
            _ = read.Parameters.AddWithValue("$now", now);
            _ = read.Parameters.AddWithValue("$keep", RetainedMessagesPerRoom);
            if (await read.ExecuteScalarAsync(ct).ConfigureAwait(false) is not long oldestKept)
            {
                return 0;
            }

            floor = oldestKept;
        }

        async Task<int> RunAsync(string sql)
        {
            using SqliteCommand cmd = this.Command(sql, tx);
            _ = cmd.Parameters.AddWithValue("$room", roomId);
            _ = cmd.Parameters.AddWithValue("$floor", floor);
            _ = cmd.Parameters.AddWithValue("$now", now);
            _ = cmd.Parameters.AddWithValue("$limit", TrimBatchSize);
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        _ = await RunAsync("CREATE TEMP TABLE IF NOT EXISTS trim_ids(message_id TEXT PRIMARY KEY) WITHOUT ROWID").ConfigureAwait(false);
        _ = await RunAsync("DELETE FROM trim_ids").ConfigureAwait(false);
        _ = await RunAsync("INSERT INTO trim_ids " + TrimIdsSql).ConfigureAwait(false);

        // The row that says which room a saved file came from is about to go; the file and its path stay.
        _ = await RunAsync("UPDATE saved_attachments SET room_id = $room WHERE message_id IN (SELECT message_id FROM trim_ids)").ConfigureAwait(false);
        int removed = await RunAsync("DELETE FROM messages WHERE message_id IN (SELECT message_id FROM trim_ids)").ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        this.TrimBatchDone?.Invoke(removed);
        return removed;
    }
}
