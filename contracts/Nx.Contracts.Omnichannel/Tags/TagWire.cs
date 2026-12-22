// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Tags;

/// <summary>
/// A colored conversation tag.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class TagWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static TagWire Create() => new();

    /// <summary>Tag identifier.</summary>
    [SerializeOrder(0)]
    public Guid TagId { get; set; }

    /// <summary>Tag name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>ARGB color.</summary>
    [SerializeOrder(2)]
    public uint ColorArgb { get; set; }

    /// <summary>Display order.</summary>
    [SerializeOrder(3)]
    public int SortOrder { get; set; }

    /// <summary>Whether the tag is archived.</summary>
    [SerializeOrder(4)]
    public bool IsArchived { get; set; }
}
