// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Identifiers;

/// <summary>
/// Strongly typed organization identifier backed by a UUIDv7.
/// </summary>
/// <param name="Value">Underlying UUID value.</param>
public readonly record struct OrganizationId(Guid Value)
{
    /// <summary>Empty organization identifier sentinel.</summary>
    public static OrganizationId Empty => new(Guid.Empty);

    /// <summary>Gets a value indicating whether this identifier is empty.</summary>
    public bool IsEmpty => this.Value == Guid.Empty;

    /// <summary>Creates a new time-ordered UUIDv7 organization identifier.</summary>
    public static OrganizationId NewVersion7() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public override string ToString() => this.Value.ToString("D");
}
