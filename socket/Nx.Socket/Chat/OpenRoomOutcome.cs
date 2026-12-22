// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Client outcome of <c>OpenDirectRoom</c> or <c>CreateChannel</c>.
/// </summary>
public sealed record OpenRoomOutcome(
    OpStatus Status,
    Guid RoomId,
    RoomKind Kind,
    long LastSeq)
{
    /// <summary>Gets a value indicating whether the operation succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
