// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>One load of a room on its way, and what was taken from the room meanwhile.</summary>
internal sealed class RoomLoad(Guid roomId, List<RoomLoad> open) : IDisposable
{
    private readonly List<RoomLoad> _open = open;

    public Guid RoomId { get; } = roomId;

    /// <summary>Messages removed on this device since the load began.</summary>
    public HashSet<Guid> Removed { get; } = [];

    /// <summary>The history of the room was cleared since the load began.</summary>
    public bool IsCleared { get; set; }

    /// <summary>
    /// What the load returned, without what was removed or cleared while it was on its way: the answer can be older
    /// than that.
    /// </summary>
    public IReadOnlyList<ChatMessageItem> Filter(IReadOnlyList<ChatMessageItem> loaded)
    {
        List<ChatMessageItem> page = [];
        for (int i = 0; i < loaded.Count && !this.IsCleared; i++)
        {
            if (!this.Removed.Contains(loaded[i].MessageId))
            {
                page.Add(loaded[i]);
            }
        }

        return page;
    }

    public void Dispose() => _ = _open.Remove(this);
}
