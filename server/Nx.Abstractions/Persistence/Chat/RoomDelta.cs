// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Chat;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>One member's catch-up of a room: the changed rows, and what that member no longer sees.</summary>
/// <param name="Limited"><paramref name="Messages"/> is the newest page and the client replaces its local copy.</param>
/// <param name="Messages">Visible rows in ascending sequence order.</param>
/// <param name="ClearedUpToSeq">The member's cleared-before sequence.</param>
/// <param name="HiddenMessageIds">Ids the member hid from the asked sequence up; empty when <paramref name="Limited"/>.</param>
public sealed record RoomDelta(
    bool Limited,
    IReadOnlyList<MessageRecord> Messages,
    long ClearedUpToSeq,
    IReadOnlyList<Guid> HiddenMessageIds)
{
    /// <summary>The rows and their paging flag, for a reader that needs no more.</summary>
    public void Deconstruct(out bool limited, out IReadOnlyList<MessageRecord> messages)
    {
        limited = this.Limited;
        messages = this.Messages;
    }
}
