// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Rooms, and the removal of everything that belongs to a room.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    private readonly RoomWriteWatches _roomWrites = new();

    // Used on the store's queue only.
    private readonly StoredRoomPreview _preview = new();

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyList<ConversationRoomItem>>(workerCt =>
        {
            List<ConversationRoomItem> rooms = this.ReadRooms();
            DateTimeOffset now = _time.GetUtcNow();

            // A message can have expired since the last write: it leaves the disk now, not only the answer.
            try
            {
                this.ScrubExpiredRooms(rooms, now);
            }
            catch (IOException ex)
            {
                // The disk does not take it (it is full): the rooms are still read, without the ended preview.
                this.NoteFailure(ex);
            }

            return Task.FromResult<IReadOnlyList<ConversationRoomItem>>(
                [.. rooms.Select(r => StoredRoomPreview.Applies(r) && r.LastMessageExpiresAtUtc <= now ? _preview.Sanitize(r, null, now) : r)]);
        }, ct);
    }

    /// <summary>Tests only: told of each stored room that is decoded.</summary>
    internal Action? RoomDecoded { get; set; }

    // Newest activity first.
    private List<ConversationRoomItem> ReadRooms()
    {
        List<ConversationRoomItem> rooms = this.Read(s =>
        {
            List<ConversationRoomItem> read = [];
            foreach (RoomRow row in s.Scan<RoomRow>())
            {
                if (this.Parse(row) is { } room)
                {
                    read.Add(room);
                }
            }

            return read;
        });
        rooms.Sort(static (a, b) =>
        {
            int activity = b.LastActivityAtUtc.ToUnixTimeMilliseconds().CompareTo(a.LastActivityAtUtc.ToUnixTimeMilliseconds());
            return activity != 0 ? activity : string.CompareOrdinal(a.RoomId.ToString("D"), b.RoomId.ToString("D"));
        });
        return rooms;
    }

    // Writes each room whose preview ended. What the caller read stays as it was.
    private void ScrubExpiredRooms(List<ConversationRoomItem> rooms, DateTimeOffset now)
    {
        List<ConversationRoomItem> ended = [.. rooms.Where(r => r.LastMessageExpiresAtUtc is { } end && end <= now)];
        if (ended.Count > 0)
        {
            this.Write(w =>
            {
                foreach (ConversationRoomItem room in ended)
                {
                    this.PutRoom(w, room);
                }
            });
        }
    }

    // Writes the stored room again under the preview rule, after a message of the room was written or removed.
    private void ScrubRoom(StoreWrite w, Guid roomId)
    {
        if (this.ReadRoom(w, roomId) is { } room && StoredRoomPreview.Applies(room))
        {
            this.PutRoom(w, room);
        }
    }

    private ConversationRoomItem? Parse(in RoomRow row)
    {
        this.RoomDecoded?.Invoke();
        return JsonSerializer.Deserialize(row.Payload, LocalStoreJsonContext.Default.ConversationRoomItem);
    }

    private ConversationRoomItem? ReadRoom(StoreWrite w, Guid roomId)
        => w.Table<RoomRow>().TryFindByKey(roomId, out RoomRow row) ? this.Parse(row) : null;

    private ConversationRoomItem Sanitize(StoreWrite w, ConversationRoomItem room)
    {
        if (!StoredRoomPreview.Applies(room))
        {
            return room;
        }

        ChatMessageItem? shown = null;
        if (room.LastMessageSeq > 0)
        {
            foreach (MessageRow row in w.Table<MessageRow>().WhereRange(
                MessageRow.IndexByRoomIdAndOrder, (room.RoomId, -room.LastMessageSeq), (room.RoomId, -room.LastMessageSeq), true, true))
            {
                shown = Parse(row);
                break;
            }
        }

        return _preview.Sanitize(room, shown, _time.GetUtcNow());
    }

    private void PutRoom(StoreWrite w, ConversationRoomItem room)
    {
        ConversationRoomItem item = this.Sanitize(w, room);
        if (!ReferenceEquals(item, room))
        {
            w.NoteRemoval();
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(item with { AvatarBytes = null }, LocalStoreJsonContext.Default.ConversationRoomItem);
        if (!w.Table<RoomRow>().TryFindByKey(item.RoomId, out RoomRow held) || !payload.AsSpan().SequenceEqual(held.Payload))
        {
            w.Put(new RoomRow { Id = item.RoomId, Payload = payload });
        }
    }

    /// <inheritdoc />
    public IRoomListReplacement BeginRoomListReplacement() => _roomWrites.Begin(this.ReplaceRoomsCoreAsync);

    // The writes to leave alone are read when the replacement runs, after everything queued before it.
    private Task ReplaceRoomsCoreAsync(IReadOnlyList<ConversationRoomItem> rooms, Func<IReadOnlyDictionary<Guid, bool>> written, CancellationToken ct)
    {
        return _queue.RunAsync(workerCt =>
        {
            List<ConversationRoomItem> fresh = RoomWriteWatches.Filter(rooms, written(), out HashSet<Guid> kept);
            this.Write(w =>
            {
                // No list from the server says who is a stranger, so the flag the store has for a room stays. The pass
                // after an answered contacts read changes it, by writing the one room.
                List<Guid> existing = [];
                HashSet<Guid> strangers = [];
                foreach (RoomRow row in w.Table<RoomRow>().Scan())
                {
                    existing.Add(row.Id);
                    if (this.Parse(row) is { IsStranger: true })
                    {
                        _ = strangers.Add(row.Id);
                    }
                }

                foreach (Guid roomId in existing)
                {
                    if (!kept.Contains(roomId))
                    {
                        DeleteRoomRows(w, roomId);
                    }
                }

                foreach (ConversationRoomItem room in fresh)
                {
                    this.PutRoom(w, strangers.Contains(room.RoomId) ? room with { IsStranger = true } : room);
                }
            });
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task SetStrangerFlagsAsync(IReadOnlySet<Guid> friendMemberIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(friendMemberIds);
        return _queue.RunAsync(workerCt =>
        {
            List<ConversationRoomItem> changed = [];
            foreach (ConversationRoomItem room in this.ReadRooms())
            {
                if (StrangerFlag.Changed(room, friendMemberIds) is { } marked)
                {
                    changed.Add(marked);
                }
            }

            this.Write(w =>
            {
                foreach (ConversationRoomItem room in changed)
                {
                    this.PutRoom(w, room);
                }
            });
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        _roomWrites.Note(room.RoomId, removed: false);
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                // A room as the server gives it does not say who is a stranger: the flag the store has stays.
                bool keeps = !room.IsStranger && this.ReadRoom(w, room.RoomId) is { IsStranger: true };
                this.PutRoom(w, keeps ? room with { IsStranger = true } : room);
            });
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        _roomWrites.Note(roomId, removed: true);
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w => DeleteRoomRows(w, roomId));
            return Task.CompletedTask;
        }, ct);
    }

    private static void DeleteRoomRows(StoreWrite w, Guid roomId)
    {
        IReadOnlyList<Guid> messages = Keys(RoomMessages(w.Table<MessageRow>(), roomId), static r => r.Id);

        // Saved paths are found through the room's messages too. The saved file itself stays.
        List<Guid> paths = [.. messages];
        foreach (SavedPathRow row in w.Table<SavedPathRow>().WhereIndex(SavedPathRow.IndexByRoomId, roomId))
        {
            paths.Add(row.Id);
        }

        List<Guid> kept = [];
        foreach (KeptRow row in w.Table<KeptRow>().WhereIndex(KeptRow.IndexByRoomId, roomId))
        {
            kept.Add(row.Id);
        }

        foreach (Guid id in paths)
        {
            _ = w.Delete<SavedPathRow>(id);
        }

        foreach (Guid id in messages)
        {
            _ = w.Delete<MessageRow>(id);
        }

        foreach (Guid id in kept)
        {
            _ = w.Delete<KeptRow>(id);
        }

        bool room = w.Delete<RoomRow>(roomId);
        _ = w.Delete<MemberListRow>(roomId);
        _ = w.Delete<DraftRow>(roomId);
        _ = w.Delete<CursorRow>(roomId);
        if (room || messages.Count > 0)
        {
            w.NoteRemoval();
        }
    }
}
