// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Client outcome of <c>SyncRoom</c>.
/// </summary>
public sealed record SyncRoomOutcome(
    OpStatus Status,
    Guid RoomId,
    bool HasMore,
    IReadOnlyList<ChatMessageSnapshot> Messages)
{
    /// <summary>The member cleared the room's history up to this sequence; 0 when never.</summary>
    public long ClearedUpToSeq { get; init; }

    /// <summary>Messages the member hid at or above the lowest sequence sent.</summary>
    public IReadOnlyList<Guid> HiddenMessageIds { get; init; } = [];

    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
