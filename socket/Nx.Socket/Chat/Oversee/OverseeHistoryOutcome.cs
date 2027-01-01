// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Messages;

namespace Nx.Socket.Chat.Oversee;

/// <summary>
/// Client outcome of <c>ReadOverseeRoomHistory</c>. Held in memory only; never persisted to the local store.
/// </summary>
public sealed record OverseeHistoryOutcome(
    OpStatus Status,
    bool HasMore,
    IReadOnlyList<ChatMessageSnapshot> Messages)
{
    /// <summary>Gets a value indicating whether the oversee read succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
