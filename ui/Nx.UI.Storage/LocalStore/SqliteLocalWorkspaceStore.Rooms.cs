// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.LocalStore;

/// <content>Rooms, and the removal of everything that belongs to a room.</content>
public sealed partial class SqliteLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyList<ConversationRoomItem>>(async workerCt =>
        {
            List<ConversationRoomItem> rooms = await this.ReadRoomsAsync(workerCt).ConfigureAwait(false);
            DateTimeOffset now = _time.GetUtcNow();

            // A message can have expired since the last write: it leaves the disk now, not only the answer.
            try
            {
                await this.ScrubExpiredRoomsAsync(rooms, now, workerCt).ConfigureAwait(false);
            }
            catch (SqliteException ex)
            {
                // The disk does not take it (it is full): the rooms are still read, without the ended preview.
                this.NoteDamage(ex);
            }

            return [.. rooms.Select(r => StoredRoomPreview.Applies(r) && r.LastMessageExpiresAtUtc <= now ? _preview.Sanitize(r, null, now) : r)];
        }, ct);
    }

    private async Task<List<ConversationRoomItem>> ReadRoomsAsync(CancellationToken ct, SqliteTransaction? tx = null)
    {
        List<ConversationRoomItem> result = [];
        using SqliteCommand cmd = this.Command("SELECT payload FROM rooms ORDER BY sort_key DESC, room_id", tx);
        using SqliteDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            ConversationRoomItem? room = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ConversationRoomItem);
            if (room is not null)
            {
                result.Add(room);
            }
        }

        return result;
    }

    // Writes each room whose preview ended. What the caller read stays as it was.
    private async Task ScrubExpiredRoomsAsync(List<ConversationRoomItem> rooms, DateTimeOffset now, CancellationToken ct)
    {
        foreach (ConversationRoomItem room in rooms)
        {
            if (room.LastMessageExpiresAtUtc is { } end && end <= now)
            {
                SqliteTransaction tx = await this.BeginAsync(ct).ConfigureAwait(false);
                await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
                await this.UpsertRoomsCoreAsync([room], tx, ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
            }
        }
    }

    // Writes the stored room again under the preview rule, after a message of the room was written or removed.
    private async Task ScrubRoomAsync(Guid roomId, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command("SELECT payload FROM rooms WHERE room_id = $room", tx);
        _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
        if (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string json
            && JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ConversationRoomItem) is { } room
            && StoredRoomPreview.Applies(room))
        {
            await this.UpsertRoomsCoreAsync([room], tx, ct).ConfigureAwait(false);
        }
    }

    private async Task<ConversationRoomItem> SanitizeAsync(ConversationRoomItem room, SqliteTransaction tx, CancellationToken ct)
    {
        if (!StoredRoomPreview.Applies(room))
        {
            return room;
        }

        ChatMessageItem? shown = null;
        if (room.LastMessageSeq > 0)
        {
            using SqliteCommand cmd = this.Command("SELECT payload FROM messages WHERE room_id = $room AND room_seq = $seq LIMIT 1", tx);
            _ = cmd.Parameters.AddWithValue("$room", Id(room.RoomId));
            _ = cmd.Parameters.AddWithValue("$seq", room.LastMessageSeq);
            if (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string json)
            {
                shown = JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ChatMessageItem);
            }
        }

        return _preview.Sanitize(room, shown, _time.GetUtcNow());
    }

    private readonly RoomWriteWatches _roomWrites = new();

    // Used on the store's queue only.
    private readonly StoredRoomPreview _preview = new();

    /// <inheritdoc />
    public IRoomListReplacement BeginRoomListReplacement() => _roomWrites.Begin(this.ReplaceRoomsCoreAsync);

    /// <inheritdoc />
    public Task ReplaceRoomsAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return this.ReplaceRoomsCoreAsync(rooms, static () => new Dictionary<Guid, bool>(), ct);
    }

    // The writes to leave alone are read when the replacement runs, after everything queued before it.
    private Task ReplaceRoomsCoreAsync(IReadOnlyList<ConversationRoomItem> rooms, Func<IReadOnlyDictionary<Guid, bool>> written, CancellationToken ct)
    {
        return _queue.RunAsync(async workerCt =>
        {
            List<ConversationRoomItem> fresh = RoomWriteWatches.Filter(rooms, written(), out HashSet<Guid> kept);
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            HashSet<string> keep = new(StringComparer.Ordinal);
            foreach (Guid roomId in kept)
            {
                _ = keep.Add(Id(roomId));
            }

            // No list from the server says who is a stranger, so the flag the store has for a room stays. The pass after an
            // answered contacts read changes it, by writing the one room.
            List<string> existing = [];
            HashSet<string> strangers = new(StringComparer.Ordinal);
            using (SqliteCommand list = this.Command("SELECT room_id, instr(payload, '\"IsStranger\":true') FROM rooms", tx))
            using (SqliteDataReader reader = await list.ExecuteReaderAsync(workerCt).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
                {
                    existing.Add(reader.GetString(0));
                    if (reader.GetInt64(1) > 0)
                    {
                        _ = strangers.Add(reader.GetString(0));
                    }
                }
            }

            foreach (string roomId in existing)
            {
                if (!keep.Contains(roomId))
                {
                    await this.DeleteRoomRowsAsync(roomId, tx, workerCt).ConfigureAwait(false);
                }
            }

            await this.UpsertRoomsCoreAsync(
                    [.. fresh.Select(r => strangers.Contains(Id(r.RoomId)) ? r with { IsStranger = true } : r)],
                    tx,
                    workerCt)
                .ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task SetStrangerFlagsAsync(IReadOnlySet<Guid> friendMemberIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(friendMemberIds);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            List<ConversationRoomItem> changed = [];
            foreach (ConversationRoomItem room in await this.ReadRoomsAsync(workerCt, tx).ConfigureAwait(false))
            {
                if (StrangerFlag.Changed(room, friendMemberIds) is { } marked)
                {
                    changed.Add(marked);
                }
            }

            await this.UpsertRoomsCoreAsync(changed, tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        _roomWrites.Note(room.RoomId, removed: false);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            // A room as the server gives it does not say who is a stranger: the flag the store has stays.
            bool keeps = !room.IsStranger && await this.HoldsStrangerAsync(room.RoomId, tx, workerCt).ConfigureAwait(false);
            await this.UpsertRoomsCoreAsync([keeps ? room with { IsStranger = true } : room], tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    private async Task<bool> HoldsStrangerAsync(Guid roomId, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command("SELECT instr(payload, '\"IsStranger\":true') FROM rooms WHERE room_id = $room", tx);
        _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is long at && at > 0;
    }

    /// <inheritdoc />
    public Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        _roomWrites.Note(roomId, removed: true);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            await this.DeleteRoomRowsAsync(Id(roomId), tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    private async Task UpsertRoomsCoreAsync(IReadOnlyList<ConversationRoomItem> rooms, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command(
            """
            INSERT INTO rooms(room_id, sort_key, payload) VALUES($room, $sort, $payload)
            ON CONFLICT(room_id) DO UPDATE SET sort_key = excluded.sort_key, payload = excluded.payload
            WHERE rooms.sort_key <> excluded.sort_key OR rooms.payload <> excluded.payload
            """,
            tx);
        SqliteParameter room = cmd.Parameters.Add("$room", SqliteType.Text);
        SqliteParameter sort = cmd.Parameters.Add("$sort", SqliteType.Integer);
        SqliteParameter payload = cmd.Parameters.Add("$payload", SqliteType.Text);
        foreach (ConversationRoomItem written in rooms)
        {
            ConversationRoomItem item = await this.SanitizeAsync(written, tx, ct).ConfigureAwait(false);
            room.Value = Id(item.RoomId);
            sort.Value = item.LastActivityAtUtc.ToUnixTimeMilliseconds();
            payload.Value = JsonSerializer.Serialize(item with { AvatarBytes = null }, LocalStoreJsonContext.Default.ConversationRoomItem);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task DeleteRoomRowsAsync(string roomId, SqliteTransaction tx, CancellationToken ct)
    {
        // Saved paths come first: they are found through the room's messages. The saved file itself stays.
        foreach (string sql in (string[])
        [
            "DELETE FROM saved_attachments WHERE room_id = $room OR message_id IN (SELECT message_id FROM messages WHERE room_id = $room)",
            "DELETE FROM rooms WHERE room_id = $room",
            "DELETE FROM messages WHERE room_id = $room",
            "DELETE FROM members WHERE room_id = $room",
            "DELETE FROM drafts WHERE room_id = $room",
            DeleteRoomKeptSql,
            "DELETE FROM room_sync_state WHERE room_id = $room",
        ])
        {
            using SqliteCommand cmd = this.Command(sql, tx);
            _ = cmd.Parameters.AddWithValue("$room", roomId);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }
}
