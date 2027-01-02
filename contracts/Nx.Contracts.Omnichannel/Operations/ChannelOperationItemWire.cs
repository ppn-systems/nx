// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Operations;

/// <summary>Generic wire item returned by a channel platform operation.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelOperationItemWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ChannelOperationItemWire Create() => new();

    /// <summary>Primary identifier of the item.</summary>
    [SerializeOrder(0)]
    public string Id { get; set; } = string.Empty;

    /// <summary>Optional secondary identifier (category, thread, or parent ID).</summary>
    [SerializeOrder(1)]
    public string SecondaryId { get; set; } = string.Empty;

    /// <summary>Primary display title.</summary>
    [SerializeOrder(2)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Secondary subtitle or summary.</summary>
    [SerializeOrder(3)]
    public string Subtitle { get; set; } = string.Empty;

    /// <summary>Extended detail text or URL.</summary>
    [SerializeOrder(4)]
    public string Detail { get; set; } = string.Empty;

    /// <summary>Short status or role badge.</summary>
    [SerializeOrder(5)]
    public string Badge { get; set; } = string.Empty;

    /// <summary>Numeric count or value.</summary>
    [SerializeOrder(6)]
    public long Count { get; set; }

    /// <summary>Timestamp in Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(7)]
    public long TimestampUnixMs { get; set; }

    /// <summary>Boolean flag associated with the item.</summary>
    [SerializeOrder(8)]
    public bool Enabled { get; set; }
}
