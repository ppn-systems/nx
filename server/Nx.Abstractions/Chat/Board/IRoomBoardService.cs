// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Board;

/// <summary>
/// Segregated application service managing shared notes and reminders on a room's board.
/// </summary>
public interface IRoomBoardService
{
    /// <summary>Lists board notes and reminders for a room.</summary>
    Task<(OpStatus Status, IReadOnlyList<RoomBoardItemRecord> Items)> ListRoomBoardItemsAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Creates or updates a board note or reminder.</summary>
    Task<(OpStatus Status, RoomBoardItemRecord? Item)> UpsertRoomBoardItemAsync(
        RequestContext context,
        BoardItemId? itemId,
        RoomId roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default);

    /// <summary>Deletes a board note or reminder.</summary>
    Task<OpStatus> DeleteRoomBoardItemAsync(
        RequestContext context,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default);
}
