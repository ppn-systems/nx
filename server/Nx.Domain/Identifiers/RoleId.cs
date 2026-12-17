// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Identifiers;

/// <summary>
/// Strongly-typed identifier for an organization RBAC role.
/// </summary>
public readonly record struct RoleId(Guid Value)
{
    /// <summary>True when the underlying GUID is <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => this.Value == Guid.Empty;

    /// <summary>Returns the canonical lowercase hex representation without hyphens.</summary>
    public override string ToString() => this.Value.ToString("N");
}
