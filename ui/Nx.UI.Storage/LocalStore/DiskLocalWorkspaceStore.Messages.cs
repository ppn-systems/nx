// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Messages and the per-room sync cursor.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    /// <inheritdoc />
    public event Action<ReleasedFiles>? FilesReleased;

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return _queue.RunAsync<IReadOnlyList<ChatMessageItem>>(workerCt =>
        {
            DateTimeOffset now = _time.GetUtcNow();
            long nowMs = now.ToUnixTimeMilliseconds();
            return Task.FromResult<IReadOnlyList<ChatMessageItem>>(this.Read(s =>
            {
                // Newest first and no further than the limit: one payload is held at a time.
                List<ChatMessageItem> result = [];
                foreach (MessageRow row in RoomMessages(s.Table<Guid, MessageRow>(), roomId))
                {
                    if (result.Count >= limit)
                    {
                        break;
                    }

                    if (row.Expiry > nowMs && Parse(row) is { } message && !(message.ExpiresAtUtc <= now))
                    {
                        result.Add(message);
                    }
                }

                result.Reverse();
                return result;
            }));
        }, ct);
    }

    /// <inheritdoc />
    public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default)
    {
        return _queue.RunAsync<long?>(workerCt =>
        {
            long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
            return Task.FromResult(this.Read<long?>(s =>
            {
                foreach (MessageRow row in RoomMessages(s.Table<Guid, MessageRow>(), roomId))
                {
                    if (row.Expiry > now)
                    {
                        return -row.Order;
                    }
                }

                return null;
            }));
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, long>> GetRoomSeqsAsync(Guid roomId, CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyDictionary<Guid, long>>(workerCt => Task.FromResult<IReadOnlyDictionary<Guid, long>>(this.Read(s =>
        {
            Dictionary<Guid, long> seqs = [];
            foreach (MessageRow row in RoomMessages(s.Table<Guid, MessageRow>(), roomId))
            {
                if (row.Order < 0)
                {
                    seqs[row.Id] = -row.Order;
                }
            }

            return seqs;
        })), ct);
    }

    /// <inheritdoc />
    public Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return _queue.RunAsync(workerCt =>
        {
            FileRelease files = new();
            ReleasedFiles? released = null;
            this.Write(w =>
            {
                this.UpsertMessagesCore(w, roomId, messages, files);
                released = Unnamed(w, files);
            });
            this.Release(released);
            this.PurgeIfDue();
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _queue.RunAsync(workerCt =>
        {
            FileRelease files = new();
            ReleasedFiles? released = null;
            bool advanced = false;
            this.Write(w =>
            {
                this.UpsertMessagesCore(w, roomId, [message], files);
                released = Unnamed(w, files);
                advanced = message.ModSeq == Cursor(w, roomId) + 1;
                if (advanced)
                {
                    AdvanceCursor(w, roomId, message.ModSeq);
                }
            });
            this.Release(released);
            this.PurgeIfDue();
            return Task.FromResult(advanced);
        }, ct);
    }

    /// <inheritdoc />
    public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, RoomRemovals removals, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(removals);
        return _queue.RunAsync(workerCt =>
        {
            FileRelease files = new();
            ReleasedFiles? released = null;
            this.Write(w =>
            {
                if (replaceRoomMessages)
                {
                    StampSavedPathRoom(w, roomId);
                    HashSet<Guid>? held = removals.HeldIds is null ? null : [.. removals.HeldIds];
                    DropMessages(w, roomId, row => held is null || held.Contains(row.Id), messages, files);
                }

                this.UpsertMessagesCore(w, roomId, messages, files);
                if (messages.Count > 0)
                {
                    AdvanceCursor(w, roomId, messages.Max(static m => m.ModSeq));
                }

                this.RemoveUnseen(w, roomId, removals);
                released = Unnamed(w, files);
            });
            this.Release(released);
            this.PurgeIfDue();
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task ApplyConversationSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, long cursor, bool replaceRoomMessages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return _queue.RunAsync(workerCt =>
        {
            FileRelease files = new();
            ReleasedFiles? released = null;
            this.Write(w =>
            {
                IReadOnlyList<StoredMessage> applied = messages;
                if (replaceRoomMessages)
                {
                    StampSavedPathRoom(w, roomId);
                    DropMessages(w, roomId, row => row.ModSeq <= cursor, messages, files);
                }
                else if (OldestSeq(w, roomId) is { } floor)
                {
                    applied = [.. messages.Where(m => m.Message.RoomSeq >= floor)];
                }

                this.UpsertMessagesCore(w, roomId, applied, files);

                // A removal below the stored rows is learned all the same, once: up to the cursor it was learned before.
                long learned = Cursor(w, roomId);
                foreach (StoredMessage skipped in messages.Except(applied))
                {
                    if (skipped.Message.RemovedFile != RemovedFileKind.None && skipped.ModSeq > learned)
                    {
                        files.Note(null, skipped.Message);
                    }
                }

                AdvanceCursor(w, roomId, cursor);
                released = Unnamed(w, files);
            });
            this.Release(released);
            this.PurgeIfDue();
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default)
        => _queue.RunAsync(workerCt => Task.FromResult(this.Read(s => s.Table<Guid, CursorRow>().TryFindByKey(roomId, out CursorRow row) ? row.ModSeq : 0L)), ct);

    /// <inheritdoc />
    public Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                _ = w.Delete<SavedPathRow>(messageId);
                this.DeleteRow(w, roomId, messageId);
                EmptyQuotes(w, roomId, [messageId], cleared: false);
                this.ScrubRoom(w, roomId);
            });
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task ClearRoomMessagesAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w => this.RemoveUnseen(w, roomId, new RoomRemovals(upToRoomSeq, [])));
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task UpdatePollAsync(Guid roomId, Guid messageId, PollItem poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        return this.UpdateStoredAsync(roomId, messageId, stored => stored.Poll is { } held ? stored with { Poll = PollItem.Merge(held, poll) } : null, ct);
    }

    /// <inheritdoc />
    public Task UpdateChannelPollAsync(Guid roomId, Guid messageId, ChannelPollItem poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        return this.UpdateStoredAsync(roomId, messageId, stored => stored.ChannelPoll is { } held ? stored with { ChannelPoll = ChannelPollItem.Merge(held, poll) } : null, ct);
    }

    /// <inheritdoc />
    public Task UpdateFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(invite);
        return this.UpdateStoredAsync(roomId, messageId, stored => stored.FriendInvite is { } held ? stored with { FriendInvite = ChannelFriendInviteItem.Merge(held, invite) } : null, ct);
    }

    private Task UpdateStoredAsync(Guid roomId, Guid messageId, Func<ChatMessageItem, ChatMessageItem?> change, CancellationToken ct)
        => _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                if (w.Table<MessageRow>().TryFindByKey(messageId, out MessageRow row)
                    && Parse(row) is { IsRecalled: false } stored
                    && stored.RoomId == roomId
                    && change(stored) is { } next)
                {
                    row.Payload = Payload(next);
                    w.Put(in row);
                }
            });
            return Task.CompletedTask;
        }, ct);

    private static ChatMessageItem? Parse(in MessageRow row)
        => JsonSerializer.Deserialize(row.Payload, LocalStoreJsonContext.Default.ChatMessageItem);

    private static byte[] Payload(ChatMessageItem item)
        => JsonSerializer.SerializeToUtf8Bytes(item, LocalStoreJsonContext.Default.ChatMessageItem);

    private static ChatMessageItem? ReadMessage(StoreWrite w, Guid messageId)
        => w.Table<MessageRow>().TryFindByKey(messageId, out MessageRow row) ? Parse(row) : null;

    private static long Cursor(StoreWrite w, Guid roomId)
        => w.Table<CursorRow>().TryFindByKey(roomId, out CursorRow row) ? row.ModSeq : 0L;

    private static void AdvanceCursor(StoreWrite w, Guid roomId, long modSeq)
    {
        if (!w.Table<CursorRow>().TryFindByKey(roomId, out CursorRow row) || row.ModSeq < modSeq)
        {
            w.Put(new CursorRow { Id = roomId, ModSeq = modSeq });
        }
    }

    // The lowest sequence held of a room, pending rows (sequence 0) aside.
    private static long? OldestSeq(StoreWrite w, Guid roomId)
    {
        long? oldest = null;
        foreach (MessageRow row in RoomMessages(w.Table<MessageRow>(), roomId))
        {
            if (row.Order != 0 && (oldest is null || -row.Order < oldest))
            {
                oldest = -row.Order;
            }
        }

        return oldest;
    }

    private void UpsertMessagesCore(StoreWrite w, Guid roomId, IReadOnlyList<StoredMessage> messages, FileRelease files)
    {
        foreach (StoredMessage stored in messages)
        {
            ChatMessageItem item = stored.Message;
            if (item.Poll is not null || item.ChannelPoll is not null || item.FriendInvite is not null)
            {
                item = item.KeepingPoll(ReadMessage(w, item.MessageId));
            }

            if (item.IsRecalled || item.RemovedFile != RemovedFileKind.None)
            {
                // The row as it was stored still names the file that goes.
                ChatMessageItem? before = ReadMessage(w, item.MessageId);
                files.Note(before, item);
                if (before is { IsRecalled: false } or { Attachment: not null })
                {
                    w.NoteRemoval();
                }
            }

            long expiry = stored.ExpiresAtUnixMs;
            MessageRow row = new()
            {
                Id = item.MessageId,
                RoomId = roomId,
                Order = -item.RoomSeq,
                Expiry = expiry > 0 ? expiry : long.MaxValue,
                ObjectId = item.Attachment is { ObjectId: var objectId } && objectId != Guid.Empty ? objectId : item.MessageId,
                ModSeq = stored.ModSeq,
                Payload = Payload(StoredMessageBytes.Strip(item)),
            };
            if (w.Table<MessageRow>().TryFindByKey(row.Id, out MessageRow held))
            {
                if (row.ModSeq < held.ModSeq
                    || (row.ModSeq == held.ModSeq && row.RoomId == held.RoomId && row.Order == held.Order
                        && row.Expiry == held.Expiry && row.Payload.AsSpan().SequenceEqual(held.Payload)))
                {
                    continue;
                }

                if (ReplacesText(in held, item))
                {
                    w.NoteRemoval();
                }
            }

            w.Put(in row);
        }

        this.ScrubRoom(w, roomId);
    }

    // An edit takes the text it replaces off the disk like any removal. Only an edited message is worth reading for it.
    private static bool ReplacesText(in MessageRow held, ChatMessageItem incoming)
        => incoming.IsEdited && Parse(held) is { } stored && !string.Equals(stored.Body, incoming.Body, StringComparison.Ordinal);

    // The rows of the room a newer answer replaces. One that the answer brings again is not a removal.
    private static void DropMessages(
        StoreWrite w, Guid roomId, Func<MessageRow, bool> drops, IReadOnlyList<StoredMessage> incoming, FileRelease files)
    {
        Dictionary<Guid, ChatMessageItem> back = [];
        foreach (StoredMessage stored in incoming)
        {
            back[stored.Message.MessageId] = stored.Message;
        }

        List<Guid> gone = [];
        foreach (MessageRow row in RoomMessages(w.Table<MessageRow>(), roomId))
        {
            if (drops(row))
            {
                gone.Add(row.Id);
                if (back.TryGetValue(row.Id, out ChatMessageItem? again) && ReplacesText(in row, again))
                {
                    w.NoteRemoval();
                }

                if (row.ObjectId != row.Id)
                {
                    _ = files.Dropped.Add(row.ObjectId);
                }
            }
        }

        foreach (Guid messageId in gone)
        {
            _ = w.Delete<MessageRow>(messageId);
            if (!back.ContainsKey(messageId))
            {
                w.NoteRemoval();
            }
        }
    }

    // The row of that message, if it is in that room.
    private void DeleteRow(StoreWrite w, Guid roomId, Guid messageId)
    {
        if (w.Table<MessageRow>().TryFindByKey(messageId, out MessageRow row) && row.RoomId == roomId)
        {
            _ = w.Delete<MessageRow>(messageId);
            w.NoteRemoval();
            _preview.NoteRemoved(roomId, -row.Order);
        }
    }

    private void RemoveUnseen(StoreWrite w, Guid roomId, RoomRemovals removals)
    {
        if (removals.ClearedUpToSeq <= 0 && removals.HiddenMessageIds.Count == 0)
        {
            return;
        }

        List<Guid> gone = [.. removals.HiddenMessageIds];
        foreach (MessageRow row in RoomMessages(w.Table<MessageRow>(), roomId))
        {
            if (row.Order < 0 && -row.Order <= removals.ClearedUpToSeq)
            {
                gone.Add(row.Id);
            }
        }

        foreach (Guid messageId in gone)
        {
            _ = w.Delete<SavedPathRow>(messageId);
            this.DeleteRow(w, roomId, messageId);
        }

        if (removals.ClearedUpToSeq > 0)
        {
            _preview.NoteCleared(roomId, removals.ClearedUpToSeq);
        }

        EmptyQuotes(w, roomId, gone, removals.ClearedUpToSeq > 0);
        this.ScrubRoom(w, roomId);
    }

    // A reply stored by this device can carry the quoted text: an empty snippet is shown as the neutral line. After a
    // clear, a quoted message that is not stored may be one of the cleared ones: its sequence is not known here.
    private static void EmptyQuotes(StoreWrite w, Guid roomId, IReadOnlyList<Guid> targets, bool cleared)
    {
        if (targets.Count == 0 && !cleared)
        {
            return;
        }

        HashSet<Guid> gone = [.. targets];
        List<MessageRow> changed = [];
        foreach (MessageRow row in RoomMessages(w.Table<MessageRow>(), roomId))
        {
            if (row.Payload.AsSpan().IndexOf("\"QuoteReply\""u8) >= 0
                && Parse(row) is { QuoteReply: { Snippet.Length: > 0 } quote } message
                && (gone.Contains(quote.TargetMessageId)
                    || (cleared && !(w.Table<MessageRow>().TryFindByKey(quote.TargetMessageId, out MessageRow target) && target.RoomId == roomId))))
            {
                MessageRow emptied = row;
                emptied.Payload = Payload(message with { QuoteReply = quote with { Snippet = string.Empty } });
                changed.Add(emptied);
            }
        }

        foreach (MessageRow row in changed)
        {
            w.Put(in row);
            w.NoteRemoval();
        }
    }

    // Those of the noted files that no stored message names by now.
    private static ReleasedFiles? Unnamed(StoreWrite w, FileRelease files)
    {
        if (files.IsEmpty)
        {
            return null;
        }

        HashSet<Guid> named = [];
        foreach (Guid objectId in files.Withdrawn.Union(files.Dropped))
        {
            if (w.Table<MessageRow>().WhereIndex(MessageRow.IndexByObjectId, objectId).Any())
            {
                _ = named.Add(objectId);
            }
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
}
