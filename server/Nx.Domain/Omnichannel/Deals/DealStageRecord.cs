// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Deals;

/// <summary>One step of the deals of an organization.</summary>
public sealed record DealStageRecord
{
    /// <summary>Gets the step id.</summary>
    public Guid Id { get; init; }

    /// <summary>Gets the step name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the ARGB color.</summary>
    public uint ColorArgb { get; init; }

    /// <summary>Gets the display order.</summary>
    public int SortOrder { get; init; }

    /// <summary>Gets a value indicating whether the step is archived.</summary>
    public bool Archived { get; init; }
}
