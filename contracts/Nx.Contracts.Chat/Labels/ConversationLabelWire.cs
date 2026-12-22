// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Labels;

/// <summary>
/// Packable wire representation of a member's personal conversation label and assigned room IDs.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConversationLabelWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ConversationLabelWire Create() => new();

    /// <summary>Unique label identifier.</summary>
    [SerializeOrder(0)]
    public Guid LabelId { get; set; }

    /// <summary>Label display name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Palette color index (<c>0..7</c>).</summary>
    [SerializeOrder(2)]
    public byte ColorIndex { get; set; }

    /// <summary>Display sort order.</summary>
    [SerializeOrder(3)]
    public int SortOrder { get; set; }

    /// <summary>Room identifiers assigned to this label.</summary>
    [SerializeOrder(4)]
    public Guid[] RoomIds { get; set; } = [];
}
