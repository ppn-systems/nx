// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Rooms;

/// <summary>
/// Client outcome of <c>SyncRooms</c>.
/// </summary>
public sealed record SyncRoomsOutcome(
    OpStatus Status,
    IReadOnlyList<ChatRoomSummarySnapshot> Rooms)
{
    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
