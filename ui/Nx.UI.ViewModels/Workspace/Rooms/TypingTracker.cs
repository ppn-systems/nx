// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// Pure receiver-side typing registry: an entry lives <see cref="EntryTtl"/> after the last
/// <c>IsTyping = true</c> push, so a crashed or disconnected sender expires without any server timer.
/// </summary>
public sealed class TypingTracker
{
    /// <summary>Time an entry stays visible after the last typing push.</summary>
    public static readonly TimeSpan EntryTtl = TimeSpan.FromSeconds(6);

    private readonly Guid _selfMemberId;
    private readonly TimeProvider _time;
    private readonly List<Entry> _entries = [];

    /// <summary>Creates a tracker that ignores <paramref name="selfMemberId"/>.</summary>
    public TypingTracker(Guid selfMemberId, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _selfMemberId = selfMemberId;
        _time = time;
    }

    /// <summary>Whether any unexpired entry exists.</summary>
    public bool HasEntries => _entries.Count > 0;

    /// <summary>Records a typing push; <c>false</c> removes the entry immediately.</summary>
    public void Observe(Guid roomId, Guid memberId, bool isTyping)
    {
        if (memberId == _selfMemberId)
        {
            return;
        }

        _ = _entries.RemoveAll(e => e.RoomId == roomId && e.MemberId == memberId);
        if (isTyping)
        {
            _entries.Add(new Entry(roomId, memberId, _time.GetUtcNow() + EntryTtl));
        }
    }

    /// <summary>Drops expired entries and returns whether any was removed.</summary>
    public bool Prune()
    {
        DateTimeOffset now = _time.GetUtcNow();
        return _entries.RemoveAll(e => e.ExpiresAt <= now) > 0;
    }

    /// <summary>Members currently typing in <paramref name="roomId"/>, oldest first.</summary>
    public List<Guid> GetTypers(Guid roomId)
    {
        _ = this.Prune();
        List<Guid> typers = [];
        foreach (Entry entry in _entries)
        {
            if (entry.RoomId == roomId)
            {
                typers.Add(entry.MemberId);
            }
        }

        return typers;
    }

    private readonly record struct Entry(Guid RoomId, Guid MemberId, DateTimeOffset ExpiresAt);
}
