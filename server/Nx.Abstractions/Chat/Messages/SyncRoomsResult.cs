// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;

namespace Nx.Abstractions.Chat.Messages;

/// <summary>
/// Outcome of <see cref="IRoomSyncService.SyncRoomsAsync"/>.
/// </summary>
public sealed record SyncRoomsResult
{
    /// <summary>Operation status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Authoritative room summaries for the caller.</summary>
    public IReadOnlyList<RoomSummaryRecord> Rooms { get; init; } = [];
}
