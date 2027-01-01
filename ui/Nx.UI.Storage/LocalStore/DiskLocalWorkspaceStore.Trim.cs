// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Database.Abstractions.Exceptions;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>
/// The device keeps the newest messages of a room, not all of them. A store trims once, some seconds after it opened,
/// and does not trim again while the app runs on: a room on screen may show rows that a later trim would remove, and a
/// sync asks about hidden messages only down to the oldest stored row. So an old row that comes back afterwards (a sync
/// or a push brings a change to it) stands alone below the kept block until the next open's trim.
/// </content>
public sealed partial class DiskLocalWorkspaceStore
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
            Queue<Guid> rooms = await _queue.RunAsync(workerCt => Task.FromResult(this.ReadTrimRooms()), ct).ConfigureAwait(false);
            while (rooms.Count > 0)
            {
                Guid room = rooms.Peek();
                int removed = await _queue.RunAsync(workerCt => Task.FromResult(this.TrimBatch(room)), ct).ConfigureAwait(false);
                if (removed < TrimBatchSize)
                {
                    _ = rooms.Dequeue();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DatabaseException
            or InvalidOperationException or OperationCanceledException)
        {
            // Nobody waits for a trim: the store closes, or does not take the write. The next open goes on.
        }
    }

    // The rooms that may hold more than a trim leaves.
    private Queue<Guid> ReadTrimRooms() => this.Read(static s =>
    {
        Dictionary<Guid, int> confirmed = [];
        foreach (MessageRow row in s.Scan<MessageRow>())
        {
            if (row.Order < 0)
            {
                confirmed[row.RoomId] = confirmed.GetValueOrDefault(row.RoomId) + 1;
            }
        }

        return new Queue<Guid>(confirmed.Where(static r => r.Value > RetainedMessagesPerRoom).Select(static r => r.Key));
    });

    // Removes rows only: the cursor, the room and its preview, the draft and the kept messages stay as they are. An
    // expired row is left to the purge, which has its own rules.
    private int TrimBatch(Guid roomId)
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        int removed = 0;
        this.Write(w =>
        {
            // The rows below the newest 400, the highest sequence first; the oldest of them go first, so that a trim
            // cut short leaves the newer rows in one block.
            int kept = 0;
            long floor = 0;
            List<Guid> below = [];
            foreach (MessageRow row in RoomMessages(w.Table<MessageRow>(), roomId))
            {
                long seq = -row.Order;
                if (seq <= 0 || row.Expiry <= now)
                {
                    continue;
                }

                if (kept < RetainedMessagesPerRoom)
                {
                    kept++;
                    floor = seq;
                }
                else if (seq < floor)
                {
                    below.Add(row.Id);
                }
            }

            foreach (Guid messageId in below.TakeLast(TrimBatchSize))
            {
                StampSavedPath(w, roomId, messageId);
                _ = w.Delete<MessageRow>(messageId);
                w.NoteRemoval();
                removed++;
            }
        });
        if (removed > 0)
        {
            this.TrimBatchDone?.Invoke(removed);
        }

        return removed;
    }
}
