// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Board;

/// <summary>
/// Packable wire representation of a note or reminder on a room board.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomBoardItemWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoomBoardItemWire Create() => new();

    /// <summary>Board item identifier.</summary>
    [SerializeOrder(0)]
    public Guid ItemId { get; set; }

    /// <summary>Owning room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Author member identifier.</summary>
    [SerializeOrder(2)]
    public Guid AuthorMemberId { get; set; }

    /// <summary>Author display name.</summary>
    [SerializeOrder(3)]
    public string AuthorName { get; set; } = string.Empty;

    /// <summary>Board item kind (<c>Note</c> or <c>Reminder</c>).</summary>
    [SerializeOrder(4)]
    public RoomBoardItemKind Kind { get; set; } = RoomBoardItemKind.Note;

    /// <summary>Short title.</summary>
    [SerializeOrder(5)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Detailed body text.</summary>
    [SerializeOrder(6)]
    public string Content { get; set; } = string.Empty;

    /// <summary>Optional reminder due timestamp in UTC Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(7)]
    public long DueAtUnixMs { get; set; }

    /// <summary>Whether the board item is pinned to the top of the board.</summary>
    [SerializeOrder(8)]
    public bool IsPinned { get; set; }

    /// <summary>Last update timestamp in UTC Unix milliseconds.</summary>
    [SerializeOrder(9)]
    public long UpdatedAtUnixMs { get; set; }
}
