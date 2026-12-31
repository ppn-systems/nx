// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Storage.LocalStore;

/// <summary>The room lists being loaded, and which rooms were written or removed since each began.</summary>
internal sealed class RoomWriteWatches
{
    private readonly Lock _lock = new();
    private readonly List<Watch> _open = [];

    public IRoomListReplacement Begin(Func<IReadOnlyList<ConversationRoomItem>, Func<IReadOnlyDictionary<Guid, bool>>, CancellationToken, Task> replace)
    {
        Watch watch = new(this, replace);
        lock (_lock)
        {
            _open.Add(watch);
        }

        return watch;
    }

    /// <summary>Called as the write is requested, so a replacement queued after it sees it.</summary>
    public void Note(Guid roomId, bool removed)
    {
        lock (_lock)
        {
            foreach (Watch watch in _open)
            {
                watch.Written[roomId] = removed;
            }
        }
    }

    /// <summary>
    /// The list to write in place of <paramref name="rooms"/>: rooms written meanwhile keep their stored row and rooms
    /// removed meanwhile stay away. <paramref name="keep"/> receives every room that must not be deleted.
    /// </summary>
    public static List<ConversationRoomItem> Filter(
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyDictionary<Guid, bool> written,
        out HashSet<Guid> keep)
    {
        List<ConversationRoomItem> fresh = [.. rooms.Where(r => !written.ContainsKey(r.RoomId))];
        keep = [.. fresh.Select(static r => r.RoomId), .. written.Where(static w => !w.Value).Select(static w => w.Key)];
        return fresh;
    }

    private sealed class Watch(
        RoomWriteWatches owner,
        Func<IReadOnlyList<ConversationRoomItem>, Func<IReadOnlyDictionary<Guid, bool>>, CancellationToken, Task> replace) : IRoomListReplacement
    {
        public Dictionary<Guid, bool> Written { get; } = [];

        public Task ReplaceAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(rooms);
            return replace(rooms, this.Snapshot, ct);
        }

        public void Dispose()
        {
            lock (owner._lock)
            {
                _ = owner._open.Remove(this);
            }
        }

        private Dictionary<Guid, bool> Snapshot()
        {
            lock (owner._lock)
            {
                return new Dictionary<Guid, bool>(this.Written);
            }
        }
    }
}
