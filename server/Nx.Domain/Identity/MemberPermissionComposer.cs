// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>The one rule for what a member may do, for every part of the server that has to judge it.</summary>
public static class MemberPermissionComposer
{
    /// <summary>
    /// The member's effective permissions at <paramref name="nowUtc"/>: the compiled assigned roles when there is at
    /// least one assignment, live or not, otherwise the fallback from the member's stored role summary.
    /// </summary>
    public static EffectivePermissionSet Compose(
        OrganizationId organizationId,
        OrganizationRole role,
        OrganizationCapabilities capabilities,
        MemberPermissionInputs inputs,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        return inputs.Assignments.Count > 0
            ? EffectivePermissionSet.FromAssignedRoles(inputs.Assignments, inputs.Catalog, nowUtc)
            : SystemRoleCatalog.CompileFallback(organizationId, role, capabilities);
    }
}
