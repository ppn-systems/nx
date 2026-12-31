// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>What another device of the member hid or cleared, played on the in-memory rooms.</summary>
public sealed partial class FakeWorkspaceSession : IRoomHistoryWorkspaceSession
{
    /// <inheritdoc />
    public event Action<RoomHistoryRemoval>? HistoryRemoved;

    /// <summary>Number of message loads so far.</summary>
    public int MessageLoadCount { get; private set; }

    /// <summary>Removes the messages as a sync would, then raises <see cref="HistoryRemoved"/>.</summary>
    public void RemoveHistoryElsewhere(RoomHistoryRemoval removal)
    {
        ArgumentNullException.ThrowIfNull(removal);
        if (_messages.TryGetValue(removal.RoomId, out List<ChatMessageItem>? list))
        {
            HashSet<Guid> gone = [.. removal.MessageIds];
            _ = list.RemoveAll(m => gone.Contains(m.MessageId) || (m.RoomSeq > 0 && m.RoomSeq <= removal.UpToSeq));
        }

        this.HistoryRemoved?.Invoke(removal);
    }
}
