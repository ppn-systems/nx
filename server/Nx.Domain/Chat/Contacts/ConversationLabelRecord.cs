// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Contacts;

/// <summary>
/// Immutable domain entity representing a member's personal conversation label and its assigned rooms.
/// </summary>
public sealed record ConversationLabelRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Owning member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Unique label identifier.</summary>
    public required LabelId Id { get; init; }

    /// <summary>Normalized label display name.</summary>
    public required string Name { get; init; }

    /// <summary>Palette color index (<c>0..7</c>).</summary>
    public byte ColorIndex { get; init; }

    /// <summary>Display sort order.</summary>
    public int SortOrder { get; init; }

    /// <summary>Distinct room identifiers tagged with this label.</summary>
    public IReadOnlyList<RoomId> RoomIds { get; init; } = [];

    /// <summary>Last modification timestamp.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
