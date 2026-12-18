// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// A colored conversation tag.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniTagWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniTagWire Create() => new();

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
