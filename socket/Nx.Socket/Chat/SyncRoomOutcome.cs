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
    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
