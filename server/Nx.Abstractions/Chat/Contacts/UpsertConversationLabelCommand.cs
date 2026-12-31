// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Contacts;

/// <summary>
/// Command to create or update a member's personal conversation label.
/// </summary>
public sealed record UpsertConversationLabelCommand
{
    /// <summary>Label identifier, or <see cref="LabelId.Empty"/> to create a new label.</summary>
    public LabelId LabelId { get; init; }

    /// <summary>Requested label display name.</summary>
    public required string Name { get; init; }

    /// <summary>Requested palette color index (<c>0..7</c>).</summary>
    public byte ColorIndex { get; init; }

    /// <summary>Requested display sort order.</summary>
    public int SortOrder { get; init; }

    /// <summary>Room identifiers assigned to the label.</summary>
    public IReadOnlyList<RoomId> RoomIds { get; init; } = [];
}
