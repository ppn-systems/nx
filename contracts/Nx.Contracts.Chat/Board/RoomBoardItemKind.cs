// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Board;

/// <summary>
/// Kind of entry stored on a room's shared board.
/// </summary>
public enum RoomBoardItemKind : byte
{
    /// <summary>Shared group or conversation note.</summary>
    Note = 1,

    /// <summary>Scheduled reminder with an optional due timestamp.</summary>
    Reminder = 2,
}
