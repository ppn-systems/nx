// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Identifiers;

/// <summary>
/// Strongly typed account invite identifier backed by a UUIDv7.
/// </summary>
/// <param name="Value">Underlying UUID value.</param>
public readonly record struct InviteId(Guid Value)
{
    /// <summary>Empty invite identifier sentinel.</summary>
    public static InviteId Empty => new(Guid.Empty);

    /// <summary>Gets a value indicating whether this identifier is empty.</summary>
    public bool IsEmpty => this.Value == Guid.Empty;

    /// <summary>Creates a new time-ordered UUIDv7 invite identifier.</summary>
    public static InviteId NewVersion7() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public override string ToString() => this.Value.ToString("D");
}
