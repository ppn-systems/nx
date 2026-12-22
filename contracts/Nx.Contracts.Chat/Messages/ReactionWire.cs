// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Messages;

/// <summary>
/// Packable wire representation of one aggregated reaction chip on a message.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ReactionWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ReactionWire Create() => new();

    /// <summary>Canonical emoji of the chip.</summary>
    [SerializeOrder(0)]
    public string Emoji { get; set; } = string.Empty;

    /// <summary>Number of members that picked this emoji.</summary>
    [SerializeOrder(1)]
    public int Count { get; set; }

    /// <summary>True when the receiving member picked this emoji; always false in broadcast pushes.</summary>
    [SerializeOrder(2)]
    public bool ReactedByMe { get; set; }

    /// <summary>First reactors of the chip ordered by reaction time, capped at <see cref="ReactionEmoji.MaxReactorIds"/>.</summary>
    [SerializeOrder(3)]
    public Guid[] ReactorIds { get; set; } = [];
}
