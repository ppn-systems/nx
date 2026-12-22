// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Board;

namespace Nx.UI.Core.Models;

/// <summary>
/// Client representation of a note or reminder on a room's shared board.
/// </summary>
public sealed record RoomBoardEntryItem
{
    /// <summary>Board item identifier.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>Owning room identifier.</summary>
    public required Guid RoomId { get; init; }

    /// <summary>Author member identifier.</summary>
    public required Guid AuthorId { get; init; }

    /// <summary>Author display name.</summary>
    public required string AuthorName { get; init; }

    /// <summary>Note or Reminder.</summary>
    public RoomBoardItemKind Kind { get; init; } = RoomBoardItemKind.Note;

    /// <summary>Title.</summary>
    public required string Title { get; init; }

    /// <summary>Detailed body text.</summary>
    public string Content { get; init; } = string.Empty;

    /// <summary>Optional reminder due timestamp (UTC).</summary>
    public DateTimeOffset? DueAtUtc { get; init; }

    /// <summary>Whether pinned to the top of the board.</summary>
    public bool IsPinned { get; init; }

    /// <summary>UTC timestamp of last update.</summary>
    public DateTimeOffset UpdatedAtUtc { get; init; }
}
