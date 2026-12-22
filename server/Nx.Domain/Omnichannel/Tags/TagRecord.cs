// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Tags;

/// <summary>An organization-scoped conversation tag. Archived tags stay attached to conversations.</summary>
public sealed record TagRecord
{
    /// <summary>Tag identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Display name (1–40 characters).</summary>
    public required string Name { get; init; }

    /// <summary>ARGB color.</summary>
    public uint ColorArgb { get; init; }

    /// <summary>Display order.</summary>
    public int SortOrder { get; init; }

    /// <summary>Whether the tag is archived.</summary>
    public bool Archived { get; init; }

    /// <summary>Creation time.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Last update time.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
