// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// A colored quick-reply topic.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniQuickReplyTopicWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniQuickReplyTopicWire Create() => new();

    /// <summary>Topic identifier.</summary>
    [SerializeOrder(0)]
    public Guid TopicId { get; set; }

    /// <summary>Topic name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>ARGB color.</summary>
    [SerializeOrder(2)]
    public uint ColorArgb { get; set; }

    /// <summary>Display order.</summary>
    [SerializeOrder(3)]
    public int SortOrder { get; set; }
}
