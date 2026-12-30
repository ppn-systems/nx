// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Deals;

/// <summary>
/// One pipeline of deals with its steps, as the caller of a list may see it.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DealPipelineWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static DealPipelineWire Create() => new();

    /// <summary>Pipeline identifier.</summary>
    [SerializeOrder(0)]
    public Guid PipelineId { get; set; }

    /// <summary>Pipeline name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Display order.</summary>
    [SerializeOrder(2)]
    public int SortOrder { get; set; }

    /// <summary>Whether the pipeline is archived.</summary>
    [SerializeOrder(3)]
    public bool IsArchived { get; set; }

    /// <summary>Member the pipeline belongs to; <see cref="Guid.Empty"/> = a shared one.</summary>
    [SerializeOrder(4)]
    public Guid OwnerMemberId { get; set; }

    /// <summary>Whether every member may use a shared pipeline.</summary>
    [SerializeOrder(5)]
    public bool ForEverybody { get; set; }

    /// <summary>Members who may use a shared pipeline that is not for everybody; empty for a caller who may not change it.</summary>
    [SerializeOrder(6)]
    public Guid[] MemberIds { get; set; } = [];

    /// <summary>Whether deals the system opens start here.</summary>
    [SerializeOrder(7)]
    public bool IsDefault { get; set; }

    /// <summary>Whether the caller may put a customer into the pipeline.</summary>
    [SerializeOrder(8)]
    public bool CanUse { get; set; }

    /// <summary>Whether the caller may change the pipeline and its steps.</summary>
    [SerializeOrder(9)]
    public bool CanChange { get; set; }

    /// <summary>Its steps in display order, archived ones last.</summary>
    [SerializeOrder(10)]
    public DealStageWire[] Stages { get; set; } = [];
}
