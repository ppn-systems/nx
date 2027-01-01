// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Board;

namespace Nx.Socket.Chat.Rooms;

/// <summary>
/// Immutable client snapshot of a note or reminder on a room board.
/// </summary>
public sealed record RoomBoardItemSnapshot(
    Guid ItemId,
    Guid RoomId,
    Guid AuthorId,
    string AuthorName,
    RoomBoardItemKind Kind,
    string Title,
    string Content,
    long DueAtUnixMs,
    bool IsPinned,
    long UpdatedAtUnixMs);
