// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Roles;

/// <summary>
/// Packable RBAC role grant: a role slug with an optional expiry.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoleGrantWire
{
    /// <summary>Wire-level bound for <see cref="Slug"/>; must equal <c>IdentityValidationPolicy.MaxSlugLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxSlug = 48 + WireBounds.TextSlack;

    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoleGrantWire Create() => new();

    /// <summary>Creates a grant for <paramref name="slug"/> that never expires.</summary>
    /// <param name="slug">Canonical lowercase role slug.</param>
    /// <returns>A permanent grant.</returns>
    public static RoleGrantWire Permanent(string slug) => new() { Slug = slug };

    /// <summary>Canonical lowercase role slug.</summary>
    [SerializeOrder(0)]
    public string Slug { get; set; } = string.Empty;

    /// <summary>UTC Unix-millisecond expiry; <c>0</c> = permanent; must be <c>0</c> or within <c>0..WireTimestamp.MaxUnixMs</c>.</summary>
    [SerializeOrder(1)]
    public long ExpiresAtUnixMs { get; set; }

    /// <summary>Returns <see langword="true"/> when every bounded member is within its wire bound.</summary>
    /// <returns>Whether this instance is within bounds.</returns>
    public bool IsWithinBounds()
    {
        if (!WireBounds.Within(this.Slug, MaxSlug))
        {
            return false;
        }

        return true;
    }
}
