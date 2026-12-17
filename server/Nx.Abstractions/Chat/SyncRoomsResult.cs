// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat;

namespace Nx.Abstractions.Chat;

/// <summary>
/// Outcome of <see cref="IChatRoomService.SyncRoomsAsync"/>.
/// </summary>
public sealed record SyncRoomsResult
{
    /// <summary>Operation status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Authoritative room summaries for the caller.</summary>
    public IReadOnlyList<RoomSummaryRecord> Rooms { get; init; } = [];
}
