// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Hydrated role assignment pairing an <see cref="OrganizationRoleDefinition"/> with its optional expiration timestamp.
/// </summary>
/// <param name="Role">Assigned role definition.</param>
/// <param name="ExpiresAtUtc">Optional UTC expiration instant (<see langword="null"/> for permanent assignment).</param>
public sealed record MemberAssignedRole(OrganizationRoleDefinition Role, DateTimeOffset? ExpiresAtUtc)
{
    /// <summary>Returns <see langword="true"/> when this assignment is live at <paramref name="nowUtc"/> (zero grace).</summary>
    public bool IsLiveAt(DateTimeOffset nowUtc)
        => this.ExpiresAtUtc is null || this.ExpiresAtUtc > nowUtc;
}
