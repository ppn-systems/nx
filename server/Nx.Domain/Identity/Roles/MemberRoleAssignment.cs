// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Persisted role assignment entry linking a member to an organization role with an optional expiration timestamp.
/// </summary>
/// <param name="RoleId">Assigned role identifier.</param>
/// <param name="ExpiresAtUtc">Optional UTC expiration instant (<see langword="null"/> for permanent assignment).</param>
public sealed record MemberRoleAssignment(RoleId RoleId, DateTimeOffset? ExpiresAtUtc)
{
    /// <summary>Returns <see langword="true"/> when this assignment is live at <paramref name="nowUtc"/> (zero grace).</summary>
    public bool IsLiveAt(DateTimeOffset nowUtc)
        => this.ExpiresAtUtc is null || this.ExpiresAtUtc > nowUtc;
}
