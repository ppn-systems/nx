// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Identifiers;

/// <summary>
/// Strongly-typed identifier for a personal conversation label.
/// </summary>
public readonly record struct LabelId(Guid Value)
{
    /// <summary>Empty <see cref="LabelId"/> sentinel.</summary>
    public static LabelId Empty => new(Guid.Empty);

    /// <summary>True when the underlying GUID is <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => this.Value == Guid.Empty;

    /// <summary>Creates a new RFC 9562 UUIDv7 <see cref="LabelId"/>.</summary>
    public static LabelId NewVersion7() => new(Guid.CreateVersion7());

    /// <summary>Returns the canonical hyphenated GUID representation.</summary>
    public override string ToString() => this.Value.ToString("D");
}
