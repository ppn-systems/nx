// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat.Board;

namespace Nx.Socket.Chat;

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
