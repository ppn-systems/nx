// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for room board notes, announcements, and reminders.
/// </summary>
public interface IRoomBoardWorkspaceSession
{
    /// <summary>Lists notes and reminders on a room's board.</summary>
    Task<IReadOnlyList<RoomBoardEntryItem>> LoadRoomBoardItemsAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Creates or updates a note or reminder on a room's board.</summary>
    Task<(OpStatus Status, RoomBoardEntryItem? Item)> UpsertRoomBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default);

    /// <summary>Deletes a note or reminder from a room's board.</summary>
    Task<OpStatus> DeleteRoomBoardItemAsync(Guid roomId, Guid itemId, CancellationToken ct = default);
}
