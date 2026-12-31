// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Board;

/// <summary>
/// Domain record for a note or reminder on a room's shared board.
/// </summary>
public sealed record RoomBoardItemRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Board item identifier.</summary>
    public required BoardItemId Id { get; init; }

    /// <summary>Owning room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Author member identifier.</summary>
    public required MemberId AuthorId { get; init; }

    /// <summary>Author display name.</summary>
    public string AuthorName { get; init; } = string.Empty;

    /// <summary>Item kind (Note or Reminder).</summary>
    public RoomBoardItemKind Kind { get; init; } = RoomBoardItemKind.Note;

    /// <summary>Short title.</summary>
    public required string Title { get; init; }

    /// <summary>Body text.</summary>
    public string Content { get; init; } = string.Empty;

    /// <summary>Optional reminder due timestamp (UTC).</summary>
    public DateTimeOffset? DueAt { get; init; }

    /// <summary>Whether pinned to the top of the board.</summary>
    public bool IsPinned { get; init; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC last-update timestamp.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
