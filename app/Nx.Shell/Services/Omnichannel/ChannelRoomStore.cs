// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Single owner of the in-memory omnichannel rooms and of their write-through to the local store. The dictionary is
/// never guarded by a lock: every caller relies on its own thread safety, exactly as before the split.
/// </summary>
internal sealed class ChannelRoomStore
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ConcurrentDictionary<Guid, ConversationRoomItem> _rooms = new();

    // Per room, the head of the last load, whose count covers everything up to it, and the customer's messages counted
    // from pushes beyond that. Only the push thread changes a set.
    private readonly ConcurrentDictionary<Guid, long> _loadedHeads = new();
    private readonly ConcurrentDictionary<Guid, HashSet<long>> _countedPushes = new();

    /// <summary>Initializes a new store; the caller keeps ownership of <paramref name="store"/> and disposes it.</summary>
    public ChannelRoomStore(ILocalWorkspaceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Raised after a room was replaced by a push (the sender decides when).</summary>
    internal event Action<ConversationRoomItem>? RoomChanged;

    /// <summary>Gets the live room dictionary for enumeration; callers may write the same dictionary while looping.</summary>
    internal IEnumerable<KeyValuePair<Guid, ConversationRoomItem>> Entries => _rooms;

    /// <summary>
    /// Gets or sets a room; reading a missing id throws <see cref="KeyNotFoundException"/>. Setting takes a loaded room,
    /// whose unread count covers its head.
    /// </summary>
    internal ConversationRoomItem this[Guid roomId]
    {
        get => _rooms[roomId];
        set
        {
            _rooms[roomId] = value;
            _loadedHeads[roomId] = value.LastSeq;
            _ = _countedPushes.TryRemove(roomId, out _);
        }
    }

    /// <summary>Stores a room a push changed; what is counted stays as it is.</summary>
    internal void SetPushed(ConversationRoomItem room) => _rooms[room.RoomId] = room;

    /// <summary>Notes a pushed message of the customer; false when the room's count already has it.</summary>
    internal bool NoteCustomerMessage(Guid roomId, long roomSeq)
        => roomSeq > _loadedHeads.GetValueOrDefault(roomId) && _countedPushes.GetOrAdd(roomId, static _ => []).Add(roomSeq);

    /// <summary>How many of the customer's messages were noted since the room was last loaded.</summary>
    internal int CountedMessages(Guid roomId) => _countedPushes.TryGetValue(roomId, out HashSet<long>? seqs) ? seqs.Count : 0;

    /// <summary>Returns whether the id is a known omnichannel room.</summary>
    internal bool Contains(Guid roomId) => _rooms.ContainsKey(roomId);

    /// <summary>Looks a room up without throwing.</summary>
    internal bool TryGet(Guid roomId, [NotNullWhen(true)] out ConversationRoomItem? room) => _rooms.TryGetValue(roomId, out room);

    /// <summary>Forgets one room.</summary>
    internal void Remove(Guid roomId)
    {
        _ = _rooms.TryRemove(roomId, out _);
        _ = _loadedHeads.TryRemove(roomId, out _);
        _ = _countedPushes.TryRemove(roomId, out _);
    }

    /// <summary>Forgets every room.</summary>
    internal void Clear()
    {
        _rooms.Clear();
        _loadedHeads.Clear();
        _countedPushes.Clear();
    }

    /// <summary>Raises <see cref="RoomChanged"/> on the calling thread.</summary>
    internal void RaiseRoomChanged(ConversationRoomItem room) => this.RoomChanged?.Invoke(room);

    /// <summary>Applies <paramref name="update"/> to a known room and writes it through to the local store.</summary>
    internal async Task UpdateAsync(Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> update, CancellationToken ct)
    {
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return;
        }

        ConversationRoomItem updated = update(room);
        _rooms[roomId] = updated;
        try
        {
            await _store.UpsertRoomAsync(updated, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write.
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
    {
        if (_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            _rooms[roomId] = room with { ChannelTagIds = update(room.ChannelTagIds) };
        }
    }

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
}
