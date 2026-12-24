// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// Messages that left the member's view: single ones (recalled, hidden or ended), a room's history up to a sequence,
/// or a room that is no longer theirs. A view that keeps copies of message text drops what this covers.
/// </summary>
internal sealed record MessageRemoval(Guid RoomId, IReadOnlySet<Guid> MessageIds, long UpToSeq = 0, bool IsWholeRoom = false)
{
    public bool Covers(Guid roomId, Guid messageId, long roomSeq)
        => this.MessageIds.Contains(messageId)
            || (roomId == this.RoomId && (this.IsWholeRoom || (roomSeq > 0 && roomSeq <= this.UpToSeq)));
}
