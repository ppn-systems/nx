// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Client outcome of <c>ReadOverseeRoomHistory</c>. Held in memory only; never persisted to the local store.
/// </summary>
public sealed record OverseeHistoryOutcome(
    OpStatus Status,
    Guid RoomId,
    bool HasMore,
    IReadOnlyList<ChatMessageSnapshot> Messages)
{
    /// <summary>Gets a value indicating whether the oversee read succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
