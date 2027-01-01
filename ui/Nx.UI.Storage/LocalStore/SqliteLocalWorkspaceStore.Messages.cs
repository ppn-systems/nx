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
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Messages and the per-room sync cursor.</content>
public sealed partial class SqliteLocalWorkspaceStore
{
    /// <inheritdoc />
    public event Action<ReleasedFiles>? FilesReleased;

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return _queue.RunAsync<IReadOnlyList<ChatMessageItem>>(async workerCt =>
        {
            List<ChatMessageItem> result = [];
            using SqliteCommand cmd = this.Command(
                """
                SELECT payload FROM messages
                WHERE room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
                ORDER BY room_seq DESC LIMIT $limit
                """);
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            DateTimeOffset now = _time.GetUtcNow();
            _ = cmd.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            _ = cmd.Parameters.AddWithValue("$limit", limit);
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                ChatMessageItem? message = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ChatMessageItem);
                // An earlier version could store a row without its end; the repair after the open may not have run yet.
                if (message is not null && !(message.ExpiresAtUtc <= now))
                {
                    result.Add(message);
                }
            }

            result.Reverse();
            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default)
    {
        return _queue.RunAsync<long?>(async workerCt =>
        {
            using SqliteCommand cmd = this.Command(
                """
                SELECT room_seq FROM messages
                WHERE room_id = $room AND NOT (expires_at_unix_ms > 0 AND expires_at_unix_ms <= $now)
                ORDER BY room_seq DESC LIMIT 1
                """);
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            _ = cmd.Parameters.AddWithValue("$now", _time.GetUtcNow().ToUnixTimeMilliseconds());
            object? value = await cmd.ExecuteScalarAsync(workerCt).ConfigureAwait(false);
            return value is long l ? l : null;
        }, ct);
    }

    /// <inheritdoc />
    public Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            FileRelease files = new();
            await this.UpsertMessagesCoreAsync(roomId, messages, files, tx, workerCt).ConfigureAwait(false);
            ReleasedFiles? released = await this.UnnamedAsync(files, tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            this.Release(released);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _queue.RunAsync<bool>(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            FileRelease files = new();
            await this.UpsertMessagesCoreAsync(roomId, [message], files, tx, workerCt).ConfigureAwait(false);
            ReleasedFiles? released = await this.UnnamedAsync(files, tx, workerCt).ConfigureAwait(false);

            long current = await this.ReadCursorAsync(roomId, tx, workerCt).ConfigureAwait(false);
            bool advanced = message.ModSeq == current + 1;
            if (advanced)
            {
                using SqliteCommand write = this.Command(
                    """
                    INSERT INTO room_sync_state(room_id, highest_mod_seq) VALUES($room, $seq)
                    ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)
                    """,
                    tx);
                _ = write.Parameters.AddWithValue("$room", Id(roomId));
                _ = write.Parameters.AddWithValue("$seq", message.ModSeq);
                _ = await write.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            this.Release(released);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
            return advanced;
        }, ct);
    }

    /// <inheritdoc />
    public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, RoomRemovals removals, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(removals);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            FileRelease files = new();
            if (replaceRoomMessages)
            {
                await this.StampSavedAttachmentRoomAsync(roomId, tx, workerCt).ConfigureAwait(false);
                using (SqliteCommand named = this.Command(
                    "SELECT json_extract(payload, '$.Attachment.ObjectId') FROM messages WHERE room_id = $room"
                    + (removals.HeldIds is null ? string.Empty : " AND message_id IN (SELECT value FROM json_each($held))"),
                    tx))
                {
                    _ = named.Parameters.AddWithValue("$room", Id(roomId));
                    if (removals.HeldIds is { } ids)
                    {
                        _ = named.Parameters.AddWithValue("$held", IdArray(ids));
                    }

                    await CollectAsync(named, files.Dropped, workerCt).ConfigureAwait(false);
                }

                using SqliteCommand delete = this.Command(
                    removals.HeldIds is null
                        ? "DELETE FROM messages WHERE room_id = $room"
                        : "DELETE FROM messages WHERE room_id = $room AND message_id IN (SELECT value FROM json_each($held))",
                    tx);
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                if (removals.HeldIds is { } held)
                {
                    _ = delete.Parameters.AddWithValue("$held", IdArray(held));
                }

                _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await this.UpsertMessagesCoreAsync(roomId, messages, files, tx, workerCt).ConfigureAwait(false);

            if (messages.Count > 0)
            {
                long maxModSeq = messages[0].ModSeq;
                for (int i = 1; i < messages.Count; i++)
                {
                    if (messages[i].ModSeq > maxModSeq)
                    {
                        maxModSeq = messages[i].ModSeq;
                    }
                }

                await this.AdvanceCursorAsync(roomId, maxModSeq, tx, workerCt).ConfigureAwait(false);
            }

            await this.RemoveUnseenAsync(roomId, removals, tx, workerCt).ConfigureAwait(false);
            ReleasedFiles? released = await this.UnnamedAsync(files, tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            this.Release(released);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, long>> GetRoomSeqsAsync(Guid roomId, CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyDictionary<Guid, long>>(async workerCt =>
        {
            Dictionary<Guid, long> seqs = [];
            using SqliteCommand cmd = this.Command("SELECT message_id, room_seq FROM messages WHERE room_id = $room AND room_seq > 0");
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                seqs[Guid.Parse(reader.GetString(0))] = reader.GetInt64(1);
            }

            return seqs;
        }, ct);
    }

    /// <inheritdoc />
    public Task ApplyConversationSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, long cursor, bool replaceRoomMessages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            IReadOnlyList<StoredMessage> applied = messages;
            FileRelease files = new();
            if (replaceRoomMessages)
            {
                await this.StampSavedAttachmentRoomAsync(roomId, tx, workerCt).ConfigureAwait(false);
                using (SqliteCommand named = this.Command("SELECT json_extract(payload, '$.Attachment.ObjectId') FROM messages WHERE room_id = $room AND mod_seq <= $cursor", tx))
                {
                    _ = named.Parameters.AddWithValue("$room", Id(roomId));
                    _ = named.Parameters.AddWithValue("$cursor", cursor);
                    await CollectAsync(named, files.Dropped, workerCt).ConfigureAwait(false);
                }

                using SqliteCommand delete = this.Command("DELETE FROM messages WHERE room_id = $room AND mod_seq <= $cursor", tx);
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                _ = delete.Parameters.AddWithValue("$cursor", cursor);
                _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }
            else
            {
                using SqliteCommand oldest = this.Command("SELECT min(room_seq) FROM messages WHERE room_id = $room AND room_seq <> 0", tx);
                _ = oldest.Parameters.AddWithValue("$room", Id(roomId));
                if (await oldest.ExecuteScalarAsync(workerCt).ConfigureAwait(false) is long floor)
                {
                    applied = [.. messages.Where(m => m.Message.RoomSeq >= floor)];
                }
            }

            await this.UpsertMessagesCoreAsync(roomId, applied, files, tx, workerCt).ConfigureAwait(false);

            // A removal below the stored rows is learned all the same, once: up to the cursor it was learned before.
            StoredMessage[] skipped = [.. messages.Except(applied).Where(static m => m.Message.RemovedFile != RemovedFileKind.None)];
            if (skipped.Length > 0)
            {
                long learned = await this.ReadCursorAsync(roomId, tx, workerCt).ConfigureAwait(false);
                foreach (StoredMessage stored in skipped.Where(m => m.ModSeq > learned))
                {
                    files.Note(null, stored.Message);
                }
            }

            await this.AdvanceCursorAsync(roomId, cursor, tx, workerCt).ConfigureAwait(false);
            ReleasedFiles? released = await this.UnnamedAsync(files, tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            this.Release(released);
            await this.PurgeIfDueAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default)
        => _queue.RunAsync<long>(workerCt => this.ReadCursorAsync(roomId, null, workerCt), ct);

    private async Task<long> ReadCursorAsync(Guid roomId, SqliteTransaction? tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command("SELECT highest_mod_seq FROM room_sync_state WHERE room_id = $room", tx);
        _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
        object? value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return value is long l ? l : 0L;
    }

    /// <inheritdoc />
    public Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            using (SqliteCommand attachments = this.Command("DELETE FROM saved_attachments WHERE message_id = $message", tx))
            {
                _ = attachments.Parameters.AddWithValue("$message", Id(messageId));
                _ = await attachments.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            using (SqliteCommand delete = this.Command("DELETE FROM messages WHERE message_id = $message AND room_id = $room RETURNING room_seq", tx))
            {
                _ = delete.Parameters.AddWithValue("$message", Id(messageId));
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                if (await delete.ExecuteScalarAsync(workerCt).ConfigureAwait(false) is long seq)
                {
                    _preview.NoteRemoved(roomId, seq);
                }
            }

            await this.EmptyQuotesAsync(roomId, [messageId], cleared: false, tx, workerCt).ConfigureAwait(false);
            await this.ScrubRoomAsync(roomId, tx, workerCt).ConfigureAwait(false);

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task ClearRoomMessagesAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            await this.RemoveUnseenAsync(roomId, new RoomRemovals(upToRoomSeq, []), tx, workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    private async Task RemoveUnseenAsync(Guid roomId, RoomRemovals removals, SqliteTransaction tx, CancellationToken ct)
    {
        if (removals.ClearedUpToSeq <= 0 && removals.HiddenMessageIds.Count == 0)
        {
            return;
        }

        List<Guid> gone = [.. removals.HiddenMessageIds];
        using (SqliteCommand cleared = this.Command("SELECT message_id FROM messages WHERE room_id = $room AND room_seq > 0 AND room_seq <= $seq", tx))
        {
            _ = cleared.Parameters.AddWithValue("$room", Id(roomId));
            _ = cleared.Parameters.AddWithValue("$seq", removals.ClearedUpToSeq);
            using SqliteDataReader reader = await cleared.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                gone.Add(Guid.Parse(reader.GetString(0)));
            }
        }

        foreach (Guid messageId in gone)
        {
            using (SqliteCommand attachments = this.Command("DELETE FROM saved_attachments WHERE message_id = $message", tx))
            {
                _ = attachments.Parameters.AddWithValue("$message", Id(messageId));
                _ = await attachments.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using SqliteCommand delete = this.Command("DELETE FROM messages WHERE message_id = $message AND room_id = $room RETURNING room_seq", tx);
            _ = delete.Parameters.AddWithValue("$message", Id(messageId));
            _ = delete.Parameters.AddWithValue("$room", Id(roomId));
            if (await delete.ExecuteScalarAsync(ct).ConfigureAwait(false) is long seq)
            {
                _preview.NoteRemoved(roomId, seq);
            }
        }

        if (removals.ClearedUpToSeq > 0)
        {
            _preview.NoteCleared(roomId, removals.ClearedUpToSeq);
        }

        await this.EmptyQuotesAsync(roomId, gone, removals.ClearedUpToSeq > 0, tx, ct).ConfigureAwait(false);
        await this.ScrubRoomAsync(roomId, tx, ct).ConfigureAwait(false);
    }

    // A reply stored by this device can carry the quoted text: an empty snippet is shown as the neutral line. After a
    // clear, a quoted message that is not stored may be one of the cleared ones: its sequence is not known here.
    private async Task EmptyQuotesAsync(Guid roomId, IReadOnlyList<Guid> targets, bool cleared, SqliteTransaction tx, CancellationToken ct)
    {
        if (targets.Count == 0 && !cleared)
        {
            return;
        }

        using SqliteCommand cmd = this.Command(
            """
            UPDATE messages SET payload = json_set(payload, '$.QuoteReply.Snippet', '')
            WHERE room_id = $room AND json_extract(payload, '$.QuoteReply.Snippet') <> ''
                AND (
                    json_extract(payload, '$.QuoteReply.TargetMessageId') IN (SELECT value FROM json_each($targets))
                    OR ($cleared AND json_extract(payload, '$.QuoteReply.TargetMessageId') NOT IN (
                        SELECT message_id FROM messages WHERE room_id = $room)))
            """,
            tx);
        _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
        _ = cmd.Parameters.AddWithValue("$targets", IdArray(targets));
        _ = cmd.Parameters.AddWithValue("$cleared", cleared);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static string IdArray(IReadOnlyList<Guid> ids) => ids.Count == 0 ? "[]" : "[\"" + string.Join("\",\"", ids.Select(Id)) + "\"]";

    // The rows that link a saved path to this room are about to go: note the room on the saved path first.
    private async Task StampSavedAttachmentRoomAsync(Guid roomId, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand stamp = this.Command(
            "UPDATE saved_attachments SET room_id = $room WHERE message_id IN (SELECT message_id FROM messages WHERE room_id = $room)",
            tx);
        _ = stamp.Parameters.AddWithValue("$room", Id(roomId));
        _ = await stamp.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private async Task AdvanceCursorAsync(Guid roomId, long modSeq, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cursor = this.Command(
            """
            INSERT INTO room_sync_state(room_id, highest_mod_seq) VALUES($room, $seq)
            ON CONFLICT(room_id) DO UPDATE SET highest_mod_seq = max(highest_mod_seq, excluded.highest_mod_seq)
            """,
            tx);
        _ = cursor.Parameters.AddWithValue("$room", Id(roomId));
        _ = cursor.Parameters.AddWithValue("$seq", modSeq);
        _ = await cursor.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task CollectAsync(SqliteCommand command, HashSet<Guid> into, CancellationToken ct)
    {
        using SqliteDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (!await reader.IsDBNullAsync(0, ct).ConfigureAwait(false) && Guid.TryParse(reader.GetString(0), out Guid objectId))
            {
                _ = into.Add(objectId);
            }
        }
    }

    // Those of the noted files that no stored message names by now.
    private async Task<ReleasedFiles?> UnnamedAsync(FileRelease files, SqliteTransaction tx, CancellationToken ct)
    {
        if (files.IsEmpty)
        {
            return null;
        }

        HashSet<Guid> named = [];
        using (SqliteCommand cmd = this.Command(
            """
            SELECT json_extract(payload, '$.Attachment.ObjectId') FROM messages
            WHERE json_extract(payload, '$.Attachment.ObjectId') IN (SELECT value FROM json_each($ids))
            """,
            tx))
        {
            _ = cmd.Parameters.AddWithValue("$ids", "[" + string.Join(",", files.Withdrawn.Union(files.Dropped).Select(static id => "\"" + id.ToString("D") + "\"")) + "]");
            await CollectAsync(cmd, named, ct).ConfigureAwait(false);
        }

        return files.Except(named);
    }

    private void Release(ReleasedFiles? released)
    {
        if (released is not null)
        {
            this.FilesReleased?.Invoke(released);
        }
    }

    private async Task UpsertMessagesCoreAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, FileRelease files, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command(
            """
            INSERT INTO messages(message_id, room_id, room_seq, mod_seq, expires_at_unix_ms, payload)
            VALUES($message, $room, $seq, $mod, $exp, $payload)
            ON CONFLICT(message_id) DO UPDATE SET
                room_id = excluded.room_id, room_seq = excluded.room_seq, mod_seq = excluded.mod_seq,
                expires_at_unix_ms = excluded.expires_at_unix_ms, payload = excluded.payload
            WHERE excluded.mod_seq >= messages.mod_seq
                AND (excluded.payload <> messages.payload OR excluded.mod_seq <> messages.mod_seq
                    OR excluded.room_seq <> messages.room_seq OR excluded.expires_at_unix_ms <> messages.expires_at_unix_ms
                    OR excluded.room_id <> messages.room_id)
            """,
            tx);
        SqliteParameter message = cmd.Parameters.Add("$message", SqliteType.Text);
        SqliteParameter room = cmd.Parameters.Add("$room", SqliteType.Text);
        SqliteParameter seq = cmd.Parameters.Add("$seq", SqliteType.Integer);
        SqliteParameter mod = cmd.Parameters.Add("$mod", SqliteType.Integer);
        SqliteParameter exp = cmd.Parameters.Add("$exp", SqliteType.Integer);
        SqliteParameter payload = cmd.Parameters.Add("$payload", SqliteType.Text);
        room.Value = Id(roomId);
        foreach (StoredMessage stored in messages)
        {
            ChatMessageItem item = stored.Message;
            if (item.Poll is not null || item.ChannelPoll is not null || item.FriendInvite is not null)
            {
                item = item.KeepingPoll(await this.ReadMessageAsync(item.MessageId, tx, ct).ConfigureAwait(false));
            }

            if (item.IsRecalled || item.RemovedFile != RemovedFileKind.None)
            {
                // The row as it was stored still names the file that goes.
                files.Note(await this.ReadMessageAsync(item.MessageId, tx, ct).ConfigureAwait(false), item);
            }

            message.Value = Id(item.MessageId);
            seq.Value = item.RoomSeq;
            mod.Value = stored.ModSeq;
            exp.Value = stored.ExpiresAtUnixMs;
            payload.Value = JsonSerializer.Serialize(StripBytes(item), LocalStoreJsonContext.Default.ChatMessageItem);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await this.ScrubRoomAsync(roomId, tx, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task UpdatePollAsync(Guid roomId, Guid messageId, PollItem poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        return _queue.RunAsync<bool>(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            ChatMessageItem? stored = await this.ReadMessageAsync(messageId, tx, workerCt).ConfigureAwait(false);
            if (stored is not { IsRecalled: false, Poll: { } held } || stored.RoomId != roomId)
            {
                return false;
            }

            using SqliteCommand cmd = this.Command("UPDATE messages SET payload = $payload WHERE message_id = $message", tx);
            _ = cmd.Parameters.AddWithValue("$message", Id(messageId));
            _ = cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(stored with { Poll = PollItem.Merge(held, poll) }, LocalStoreJsonContext.Default.ChatMessageItem));
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            return true;
        }, ct);
    }

    /// <inheritdoc />
    public Task UpdateChannelPollAsync(Guid roomId, Guid messageId, ChannelPollItem poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        return _queue.RunAsync<bool>(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            ChatMessageItem? stored = await this.ReadMessageAsync(messageId, tx, workerCt).ConfigureAwait(false);
            if (stored is not { IsRecalled: false, ChannelPoll: { } held } || stored.RoomId != roomId)
            {
                return false;
            }

            using SqliteCommand cmd = this.Command("UPDATE messages SET payload = $payload WHERE message_id = $message", tx);
            _ = cmd.Parameters.AddWithValue("$message", Id(messageId));
            _ = cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(stored with { ChannelPoll = ChannelPollItem.Merge(held, poll) }, LocalStoreJsonContext.Default.ChatMessageItem));
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            return true;
        }, ct);
    }

    /// <inheritdoc />
    public Task UpdateFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(invite);
        return _queue.RunAsync<bool>(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            ChatMessageItem? stored = await this.ReadMessageAsync(messageId, tx, workerCt).ConfigureAwait(false);
            if (stored is not { IsRecalled: false, FriendInvite: { } held } || stored.RoomId != roomId)
            {
                return false;
            }

            using SqliteCommand cmd = this.Command("UPDATE messages SET payload = $payload WHERE message_id = $message", tx);
            _ = cmd.Parameters.AddWithValue("$message", Id(messageId));
            _ = cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(stored with { FriendInvite = ChannelFriendInviteItem.Merge(held, invite) }, LocalStoreJsonContext.Default.ChatMessageItem));
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            await tx.CommitAsync(workerCt).ConfigureAwait(false);
            return true;
        }, ct);
    }

    private async Task<ChatMessageItem?> ReadMessageAsync(Guid messageId, SqliteTransaction tx, CancellationToken ct)
    {
        using SqliteCommand cmd = this.Command("SELECT payload FROM messages WHERE message_id = $message", tx);
        _ = cmd.Parameters.AddWithValue("$message", Id(messageId));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string json
            ? JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ChatMessageItem)
            : null;
    }

    internal static ChatMessageItem StripBytes(ChatMessageItem item)
        => item.Attachment is { ImageBytes: not null } attachment
            ? item with { Attachment = attachment with { ImageBytes = null } }
            : item;
}
