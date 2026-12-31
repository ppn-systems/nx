// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Messages;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>One load of a room on its way, and what happened to the room meanwhile that its answer may not show.</summary>
internal sealed class RoomLoad(Guid roomId, List<RoomLoad> open, Func<ChatMessageItem, bool> isCleared) : IDisposable
{
    private readonly List<RoomLoad> _open = open;

    private readonly Dictionary<Guid, ChatMessageItem> _changed = [];

    public Guid RoomId { get; } = roomId;

    /// <summary>True when the room was dropped since the load began: its answer is not for a row listed later.</summary>
    public bool IsVoid { get; set; }

    /// <summary>Messages removed on this device since the load began.</summary>
    public HashSet<Guid> Removed { get; } = [];

    /// <summary>
    /// Whether <paramref name="row"/> is a later version of the message than <paramref name="other"/>. Internal rows
    /// carry the change in <see cref="ChatMessageItem.ModSeq"/>, channel rows in <see cref="ChatMessageItem.ChangeSeq"/>.
    /// </summary>
    public static bool IsNewer(ChatMessageItem row, ChatMessageItem other)
        => row.ModSeq > other.ModSeq || row.ChangeSeq > other.ChangeSeq;

    /// <summary>Records a change of a message the room does not hold, which therefore has no row to go to.</summary>
    public void Record(ChatMessageItem changed)
    {
        if (!_changed.TryGetValue(changed.MessageId, out ChatMessageItem? earlier) || IsNewer(changed, earlier))
        {
            _changed[changed.MessageId] = changed;
        }
    }

    /// <summary>
    /// What the load returned, with the later versions that arrived meanwhile, and without what was removed or cleared while it was on its way: the answer can be older
    /// than that.
    /// </summary>
    public IReadOnlyList<ChatMessageItem> Filter(IReadOnlyList<ChatMessageItem> loaded)
    {
        List<ChatMessageItem> page = [];
        for (int i = 0; i < loaded.Count; i++)
        {
            if (!this.Removed.Contains(loaded[i].MessageId) && !isCleared(loaded[i]))
            {
                page.Add(_changed.TryGetValue(loaded[i].MessageId, out ChatMessageItem? changed) && IsNewer(changed, loaded[i])
                    ? changed
                    : loaded[i]);
            }
        }

        return page;
    }

    public void Dispose() => _ = _open.Remove(this);
}
