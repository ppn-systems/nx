// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// A colored quick-reply topic.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class QuickReplyTopicWire
{
    /// <summary>Wire-level bound for <see cref="Name"/>; must equal <c>QuickReplyService.TopicNameMaxLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxName = 40 + WireBounds.TextSlack;

    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static QuickReplyTopicWire Create() => new();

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

    /// <summary>Returns <see langword="true"/> when every bounded member is within its wire bound.</summary>
    /// <returns>Whether this instance is within bounds.</returns>
    public bool IsWithinBounds()
    {
        if (!WireBounds.Within(this.Name, MaxName))
        {
            return false;
        }

        return true;
    }
}
