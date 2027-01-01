// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Oversee;

/// <summary>
/// Client outcome of <c>ListOverseeRooms</c>.
/// </summary>
public sealed record OverseeRoomsOutcome(
    OpStatus Status,
    bool HasMore,
    IReadOnlyList<OverseeRoomSnapshot> Rooms)
{
    /// <summary>Gets a value indicating whether the oversee listing succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
