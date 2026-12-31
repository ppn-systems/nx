// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.Core.Models;

/// <summary>
/// Immutable client representation of a personal conversation label and its tagged room IDs.
/// </summary>
public sealed record ConversationLabelItem
{
    /// <summary>Unique label identifier.</summary>
    public required Guid LabelId { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>Palette color index (<c>0..7</c>).</summary>
    public byte ColorIndex { get; init; }

    /// <summary>Display sort order.</summary>
    public int SortOrder { get; init; }

    /// <summary>Room identifiers assigned to this label.</summary>
    public IReadOnlyList<Guid> RoomIds { get; init; } = [];
}
