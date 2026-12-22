// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
