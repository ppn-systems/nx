// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Identifiers;

/// <summary>
/// Strongly typed device session identifier backed by a UUIDv7.
/// </summary>
/// <param name="Value">Underlying UUID value.</param>
public readonly record struct DeviceSessionId(Guid Value)
{
    /// <summary>Empty device session identifier sentinel.</summary>
    public static DeviceSessionId Empty => new(Guid.Empty);

    /// <summary>Gets a value indicating whether this identifier is empty.</summary>
    public bool IsEmpty => this.Value == Guid.Empty;

    /// <summary>Creates a new time-ordered UUIDv7 device session identifier.</summary>
    public static DeviceSessionId NewVersion7() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public override string ToString() => this.Value.ToString("D");
}
