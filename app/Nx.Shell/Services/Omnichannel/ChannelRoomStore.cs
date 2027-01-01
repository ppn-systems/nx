// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Single owner of the in-memory omnichannel rooms, of their unread counts and of their write-through to the local
/// store. Reads take no lock; every write of a room is made under one lock together with what its count is derived
/// from, and no caller sets <see cref="ConversationRoomItem.UnreadCount"/> or the read position itself.
/// </summary>
internal sealed class ChannelRoomStore
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ConcurrentDictionary<Guid, ConversationRoomItem> _rooms = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Tally> _tallies = [];

    // Rooms the server said are not the member's any more, each with the number of its removal; until a push or a
    // later list gives one back.
    private readonly ConcurrentDictionary<Guid, long> _taken = new();
    private long _removalCount;
    private long _pushCount;
    private bool _closed;
    private readonly WaitingChannelMessages _waiting;

    /// <summary>Initializes a new store; the caller keeps ownership of <paramref name="store"/> and disposes it.</summary>
    public ChannelRoomStore(ILocalWorkspaceStore store, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _waiting = new WaitingChannelMessages(time ?? TimeProvider.System);
    }

    /// <summary>Raised after a room was replaced by a push (the sender decides when).</summary>
    internal event Action<ConversationRoomItem>? RoomChanged;

    /// <summary>Called after <see cref="RoomChanged"/>'s listeners were told, so that what waited for the room follows.</summary>
    internal Action<Guid>? AfterRoomChanged { get; set; }

    /// <summary>Gets the live room dictionary for enumeration; callers may write the same dictionary while looping.</summary>
    internal IEnumerable<KeyValuePair<Guid, ConversationRoomItem>> Entries => _rooms;

    /// <summary>Gets a room; reading a missing id throws <see cref="KeyNotFoundException"/>.</summary>
    internal ConversationRoomItem this[Guid roomId] => _rooms[roomId];

    /// <summary>Returns whether the id is a known omnichannel room.</summary>
    internal bool Contains(Guid roomId) => _rooms.ContainsKey(roomId);

    /// <summary>Looks a room up without throwing.</summary>
    internal bool TryGet(Guid roomId, [NotNullWhen(true)] out ConversationRoomItem? room) => _rooms.TryGetValue(roomId, out room);

    /// <summary>A list asked for from now on may give back what was taken before.</summary>
    internal long RemovalMark => Interlocked.Read(ref _removalCount);

    /// <summary>Whether the room was taken away and nothing has given it back; nothing of it may be stored.</summary>
    internal bool IsTaken(Guid roomId) => _taken.ContainsKey(roomId);

    /// <summary>
    /// The server took the room away. It is remembered also for a room not held, so that a list that was asked for
    /// before cannot bring it. Returns whether it was held.
    /// </summary>
    internal bool Take(Guid roomId)
    {
        lock (_gate)
        {
            _taken[roomId] = Interlocked.Increment(ref _removalCount);
            _ = _tallies.Remove(roomId);
            _waiting.Forget(roomId);
            return _rooms.TryRemove(roomId, out _);
        }
    }

    /// <summary>
    /// Takes a server list: <paramref name="listed"/> carries the server's counts, <paramref name="carried"/> are rooms
    /// the list had no place for and that keep theirs. Every other room goes. Returns the rooms as stored, the listed
    /// ones first. <paramref name="askedAt"/> is the <see cref="RemovalMark"/> from before the list was asked for: a
    /// room taken since then is in neither.
    /// </summary>
    internal List<ConversationRoomItem> Replace(IReadOnlyList<ConversationRoomItem> listed, IReadOnlyList<ConversationRoomItem> carried, long askedAt)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return [];
            }

            listed = [.. listed.Where(r => !_taken.TryGetValue(r.RoomId, out long removal) || removal <= askedAt)];
            for (int i = 0; i < listed.Count; i++)
            {
                _ = _taken.TryRemove(listed[i].RoomId, out _);
            }

            // A carried room is one this device still had, which gives nothing back.
            carried = [.. carried.Where(r => !_taken.ContainsKey(r.RoomId))];
            HashSet<Guid> kept = [.. listed.Select(static r => r.RoomId), .. carried.Select(static r => r.RoomId)];
            foreach (Guid gone in _rooms.Keys.Where(id => !kept.Contains(id)).ToArray())
            {
                _ = _rooms.TryRemove(gone, out _);
                _ = _tallies.Remove(gone);
            }

            List<ConversationRoomItem> stored = new(listed.Count + carried.Count);
            for (int i = 0; i < listed.Count; i++)
            {
                stored.Add(this.Load(listed[i]));
            }

            for (int i = 0; i < carried.Count; i++)
            {
                stored.Add(this.RestoreCore(carried[i]));
            }

            return stored;
        }
    }

    /// <summary>Puts back a room of the local cache; what this session has counted for it stays.</summary>
    internal ConversationRoomItem Restore(ConversationRoomItem room)
    {
        lock (_gate)
        {
            return this.RestoreCore(room);
        }
    }

    /// <summary>
    /// Stores the room a conversation push makes of the one held. A room that was not held counts what was noted for
    /// it, and the message at <paramref name="waitingSeq"/> when that is not 0.
    /// </summary>
    internal ConversationRoomItem Push(Guid roomId, Func<ConversationRoomItem?, ConversationRoomItem> merge, long waitingSeq)
    {
        lock (_gate)
        {
            _ = _taken.TryRemove(roomId, out _);
            _ = _rooms.TryGetValue(roomId, out ConversationRoomItem? held);
            Tally tally = this.TallyOf(roomId);
            if (held is null && waitingSeq > 0)
            {
                _ = tally.Note(waitingSeq);
            }

            tally.LastPush = ++_pushCount;
            return this.Write(merge(held), tally);
        }
    }

    /// <summary>
    /// Takes the server's answer about one conversation asked for by itself. Returns the room as held, which is what a
    /// push made of it meanwhile, or <see langword="null"/> when it was taken away since <paramref name="askedAt"/> (the
    /// <see cref="RemovalMark"/> from before the request) or no room is taken in.
    /// </summary>
    internal ConversationRoomItem? Add(ConversationRoomItem asked, long askedAt)
    {
        lock (_gate)
        {
            if (_closed || (_taken.TryGetValue(asked.RoomId, out long removal) && removal > askedAt))
            {
                return null;
            }

            if (_rooms.TryGetValue(asked.RoomId, out ConversationRoomItem? held))
            {
                return held;
            }

            _ = _taken.TryRemove(asked.RoomId, out _);
            return this.Load(asked);
        }
    }

    /// <summary>
    /// A mark that differs after every conversation push of the room, so that a caller can tell whether the server
    /// sent the room while its own request was in flight.
    /// </summary>
    internal long PushMarkOf(Guid roomId)
    {
        lock (_gate)
        {
            return _tallies.TryGetValue(roomId, out Tally? tally) ? tally.LastPush : 0;
        }
    }

    /// <summary>
    /// Notes a pushed message of the customer, also of a room not held yet. Returns the held room when its count
    /// changed, else <see langword="null"/>.
    /// </summary>
    internal ConversationRoomItem? NoteCustomerMessage(Guid roomId, long roomSeq)
    {
        lock (_gate)
        {
            Tally tally = this.TallyOf(roomId);
            return tally.Note(roomSeq) && _rooms.TryGetValue(roomId, out ConversationRoomItem? room) ? this.Write(room, tally) : null;
        }
    }

    /// <summary>
    /// The server marked the room read up to <paramref name="upToSeq"/>. What was noted beyond it stays unread.
    /// Returns the room, or <see langword="null"/> when it is not held.
    /// </summary>
    internal ConversationRoomItem? MarkRead(Guid roomId, long upToSeq)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
            {
                return null;
            }

            Tally tally = this.TallyOf(roomId);
            tally.ReadUpTo(upToSeq);
            return this.Write(room, tally);
        }
    }

    /// <summary>
    /// Applies <paramref name="update"/> to a held room, keeping its count and read position. Returns the room, or
    /// <see langword="null"/> when it is not held.
    /// </summary>
    internal ConversationRoomItem? Update(Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> update)
    {
        lock (_gate)
        {
            return _rooms.TryGetValue(roomId, out ConversationRoomItem? room) ? this.Write(update(room), this.TallyOf(roomId)) : null;
        }
    }

    /// <summary>Forgets one room.</summary>
    internal void Remove(Guid roomId)
    {
        lock (_gate)
        {
            _ = _rooms.TryRemove(roomId, out _);
            _ = _tallies.Remove(roomId);
            _waiting.Forget(roomId);
        }
    }

    /// <summary>
    /// Looks up the room of a pushed message and, while it is not held, keeps and counts the message in the same step, so
    /// that no list can add the room in between. Nothing is kept while no room is taken in.
    /// </summary>
    internal bool TryGetOrHold(ChannelMessageSnapshot push, bool countsAsUnread, [NotNullWhen(true)] out ConversationRoomItem? room)
    {
        lock (_gate)
        {
            if (_rooms.TryGetValue(push.ConversationId, out room))
            {
                return true;
            }

            if (!_closed)
            {
                _waiting.Hold(push);
            }

            if (countsAsUnread)
            {
                _ = this.TallyOf(push.ConversationId).Note(push.Seq);
            }

            return false;
        }
    }

    /// <summary>Takes a newer state of a message that waits; returns false when it does not wait.</summary>
    internal bool TryMergeWaiting(ChannelMessageSnapshot push)
    {
        lock (_gate)
        {
            return _waiting.TryMerge(push);
        }
    }

    /// <summary>Whether messages wait for the conversation.</summary>
    internal bool HasWaiting(Guid roomId)
    {
        lock (_gate)
        {
            return _waiting.Has(roomId);
        }
    }

    /// <summary>The conversations that messages wait for.</summary>
    internal IReadOnlyList<Guid> WaitingRoomIds()
    {
        lock (_gate)
        {
            return _waiting.ConversationIds;
        }
    }

    /// <summary>What waited for a held room, in order of sequence; empty while the room is not held.</summary>
    internal IReadOnlyList<WaitingChannelMessages.Released> TakeWaiting(Guid roomId)
    {
        lock (_gate)
        {
            return _rooms.ContainsKey(roomId) ? _waiting.Take(roomId) : [];
        }
    }

    /// <summary>Forgets every message that waits.</summary>
    internal void ForgetWaiting()
    {
        lock (_gate)
        {
            _waiting.Clear();
        }
    }

    /// <summary>Forgets every room and takes none in until <see cref="Open"/>.</summary>
    internal void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _rooms.Clear();
            _tallies.Clear();
            _taken.Clear();
            _waiting.Clear();
        }
    }

    /// <summary>Takes rooms in again.</summary>
    internal void Open()
    {
        lock (_gate)
        {
            _closed = false;
        }
    }

    /// <summary>Forgets every room.</summary>
    internal void Clear()
    {
        lock (_gate)
        {
            _rooms.Clear();
            _tallies.Clear();
            _waiting.Clear();
        }
    }

    /// <summary>Raises <see cref="RoomChanged"/> on the calling thread.</summary>
    internal void RaiseRoomChanged(ConversationRoomItem room)
    {
        this.RoomChanged?.Invoke(room);
        this.AfterRoomChanged?.Invoke(room.RoomId);
    }

    /// <summary>Applies <paramref name="update"/> to a known room and writes it through to the local store.</summary>
    internal async Task UpdateAsync(Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> update, CancellationToken ct)
    {
        if (this.Update(roomId, update) is not { } updated)
        {
            return;
        }

        try
        {
            await _store.UpsertRoomAsync(updated, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write.
        }
    }

    /// <summary>The server refused because the account cannot send: the room keeps that, and the listeners are told.</summary>
    internal async Task MarkSendUnavailableAsync(Guid roomId, CancellationToken ct)
    {
        await this.UpdateAsync(roomId, r => r with { IsExternalSendUnavailable = true }, ct).ConfigureAwait(false);
        if (_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            this.RaiseRoomChanged(room);
        }
    }

    /// <summary>The reply deadline the room shows now; a send keeps it to say which deadline a refusal was decided for.</summary>
    internal DateTimeOffset? ReplyDeadlineOf(Guid roomId)
        => _rooms.TryGetValue(roomId, out ConversationRoomItem? room) ? room.ReplyDeadlineUtc : null;

    /// <summary>
    /// Records that the server refused a reply as too late, and tells the listeners. A deadline that moved since
    /// <paramref name="decidedFor"/> means the customer wrote again, so the room stays open.
    /// </summary>
    internal async Task MarkReplyRefusedAsLateAsync(Guid roomId, DateTimeOffset? decidedFor, CancellationToken ct)
    {
        await this.UpdateAsync(roomId, r => r.ReplyDeadlineUtc == decidedFor ? r with { IsReplyRefusedAsLate = true } : r, ct).ConfigureAwait(false);
        if (_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            this.RaiseRoomChanged(room);
        }
    }

    /// <summary>Writes a room to the local store without a cancellation token.</summary>
    internal async Task PersistAsync(ConversationRoomItem room)
    {
        try
        {
            await _store.UpsertRoomAsync(room, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write.
        }
    }

    /// <summary>Rewrites the tag list of a known room (read-modify-write on the dictionary, as before).</summary>
    internal void ApplyTags(Guid roomId, Func<IReadOnlyList<Guid>, IReadOnlyList<Guid>> update)
        => _ = this.Update(roomId, room => room with { ChannelTagIds = update(room.ChannelTagIds) });

    /// <summary>Returns the ids of the rooms carrying <paramref name="tagId"/>.</summary>
    internal HashSet<Guid> RoomIdsOfTag(Guid tagId)
    {
        HashSet<Guid> ids = [];
        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _rooms)
        {
            if (pair.Value.ChannelTagIds.Contains(tagId))
            {
                _ = ids.Add(pair.Key);
            }
        }

        return ids;
    }

    // A list's count covers its head; what was noted beyond it is added, and the room's head moves up to it.
    private ConversationRoomItem Load(ConversationRoomItem listed)
    {
        Tally tally = this.TallyOf(listed.RoomId);
        tally.Load(listed.LastSeq, listed.LastReadSeq, listed.UnreadCount);
        return this.Write(listed with { LastSeq = Math.Max(listed.LastSeq, tally.NewestNoted) }, tally);
    }

    private ConversationRoomItem RestoreCore(ConversationRoomItem room)
    {
        if (!_tallies.ContainsKey(room.RoomId))
        {
            this.TallyOf(room.RoomId).Load(room.LastSeq, room.LastReadSeq, room.UnreadCount);
        }

        return this.Write(room, this.TallyOf(room.RoomId));
    }

    private Tally TallyOf(Guid roomId)
    {
        if (!_tallies.TryGetValue(roomId, out Tally? tally))
        {
            tally = new Tally();
            _tallies[roomId] = tally;
        }

        return tally;
    }

    private ConversationRoomItem Write(ConversationRoomItem room, Tally tally)
    {
        ConversationRoomItem next = room with { UnreadCount = tally.Unread, LastReadSeq = tally.ReadSeq };
        if (!_closed)
        {
            _rooms[next.RoomId] = next;
        }

        return next;
    }

    // What one room's unread count is derived from. Only used under the lock.
    private sealed class Tally
    {
        // Every noted sequence is above both the loaded head and the read position.
        private readonly HashSet<long> _noted = [];
        private long _loadedHead;
        private int _loadedUnread;

        public long ReadSeq { get; private set; }

        public long LastPush { get; set; }

        public int Unread => _loadedUnread + _noted.Count;

        public long NewestNoted => _noted.Count == 0 ? 0 : _noted.Max();

        public bool Note(long seq) => seq > _loadedHead && seq > this.ReadSeq && _noted.Add(seq);

        public void Load(long head, long readSeq, int unread)
        {
            _loadedHead = head;
            _loadedUnread = unread;
            // A list computed before a mark answered must not undo it.
            this.ReadUpTo(Math.Max(this.ReadSeq, readSeq));
            _ = _noted.RemoveWhere(seq => seq <= head);
        }

        public void ReadUpTo(long seq)
        {
            this.ReadSeq = Math.Max(this.ReadSeq, seq);
            _loadedUnread = (int)Math.Min(_loadedUnread, Math.Max(0, _loadedHead - this.ReadSeq));
            _ = _noted.RemoveWhere(noted => noted <= this.ReadSeq);
        }
    }
}
