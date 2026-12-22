// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Board.C2S;

/// <summary>
/// Creates or updates a note or reminder on a room's board.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertRoomBoardItem : PacketBase<UpsertRoomBoardItem>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Title"/>; must equal ChatDomainPolicy.MaxBoardTitleLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxTitle = 120 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Content"/>; must equal ChatDomainPolicy.MaxBoardContentLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxContent = 2000 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.UpsertRoomBoardItem;

    /// <summary>Board item identifier, or <see cref="Guid.Empty"/> to create a new item.</summary>
    [SerializeOrder(0)]
    public Guid ItemId { get; set; }

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Board item kind.</summary>
    [SerializeOrder(2)]
    public RoomBoardItemKind Kind { get; set; } = RoomBoardItemKind.Note;

    /// <summary>Short title.</summary>
    [SerializeOrder(3)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Body content.</summary>
    [SerializeOrder(4)]
    public string Content { get; set; } = string.Empty;

    /// <summary>Optional reminder due timestamp in UTC Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(5)]
    public long DueAtUnixMs { get; set; }

    /// <summary>Whether the board item is pinned to the top.</summary>
    [SerializeOrder(6)]
    public bool IsPinned { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Title, MaxTitle))
        {
            failureReason = "Title exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Content, MaxContent))
        {
            failureReason = "Content exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
