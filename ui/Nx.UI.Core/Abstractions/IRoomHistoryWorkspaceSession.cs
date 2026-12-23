// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>A session that learns what the member removed from their own view, on this device or another.</summary>
public interface IRoomHistoryWorkspaceSession
{
    /// <summary>Raised when messages of an internal room left the member's view, or its list row changed with that.</summary>
    event Action<RoomHistoryRemoval>? HistoryRemoved;
}

/// <summary>What left the member's view of a room.</summary>
/// <param name="RoomId">The room.</param>
/// <param name="UpToSeq">Every message from 1 up to this sequence is gone; 0 when none is by sequence.</param>
/// <param name="MessageIds">Single messages that are gone.</param>
/// <param name="Room">The server's current list row of the room, when it was asked for: preview, unread and mentions.</param>
public sealed record RoomHistoryRemoval(
    Guid RoomId,
    long UpToSeq,
    IReadOnlyList<Guid> MessageIds,
    ConversationRoomItem? Room = null);
