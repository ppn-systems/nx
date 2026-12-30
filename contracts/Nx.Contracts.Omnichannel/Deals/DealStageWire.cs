// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Deals;

/// <summary>
/// One step of a pipeline of deals.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DealStageWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static DealStageWire Create() => new();

    /// <summary>Step identifier.</summary>
    [SerializeOrder(0)]
    public Guid StageId { get; set; }

    /// <summary>Step name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>ARGB color.</summary>
    [SerializeOrder(2)]
    public uint ColorArgb { get; set; }

    /// <summary>Display order.</summary>
    [SerializeOrder(3)]
    public int SortOrder { get; set; }

    /// <summary>Whether the step is archived.</summary>
    [SerializeOrder(4)]
    public bool IsArchived { get; set; }

    /// <summary>Pipeline the step belongs to.</summary>
    [SerializeOrder(5)]
    public Guid PipelineId { get; set; }
}
