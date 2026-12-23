// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat;

/// <summary>
/// Outcome of <see cref="IRoomSyncService.SyncRoomAsync"/>.
/// </summary>
public sealed record SyncRoomResult
{
    /// <summary>Operation status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Target room identifier.</summary>
    public RoomId RoomId { get; init; }

    /// <summary>Whether more changes than the requested limit existed: <see cref="Messages"/> is the newest page and the client replaces its local copy.</summary>
    public bool HasMore { get; init; }

    /// <summary>Returned messages ordered by ascending <see cref="MessageRecord.RoomSeq"/>.</summary>
    public IReadOnlyList<MessageRecord> Messages { get; init; } = [];

    /// <summary>The caller cleared the room's history up to this sequence; 0 when never.</summary>
    public long ClearedUpToSeq { get; init; }

    /// <summary>Messages the caller hid from the asked sequence up.</summary>
    public IReadOnlyList<Guid> HiddenMessageIds { get; init; } = [];
}
