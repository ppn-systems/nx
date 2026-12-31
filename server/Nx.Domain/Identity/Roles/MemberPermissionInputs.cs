// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// The stored inputs needed to compute one member's <see cref="EffectivePermissionSet"/>:
/// the member's role assignments and the organization role catalog they are compiled against.
/// <see cref="Catalog"/> is empty when <see cref="Assignments"/> is empty; callers fall back to the member's stored role summary then.
/// </summary>
public sealed record MemberPermissionInputs
{
    /// <summary>The member's role assignments, including optional expiry timestamps.</summary>
    public required IReadOnlyList<MemberAssignedRole> Assignments { get; init; }

    /// <summary>The whole organization role catalog; empty when <see cref="Assignments"/> is empty.</summary>
    public required IReadOnlyList<OrganizationRoleDefinition> Catalog { get; init; }
}
