// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Client outcome of <c>GetRoomHistory</c>.
/// </summary>
public sealed record RoomHistoryOutcome(
    OpStatus Status,
    Guid RoomId,
    bool HasMore,
    IReadOnlyList<ChatMessageSnapshot> Messages)
{
    /// <summary>Gets the sequence the page was read below; 0 when a request around a message found none.</summary>
    public long BeforeRoomSeq { get; init; }

    /// <summary>Gets a value indicating whether the history query succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
