// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Roles;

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

        Dictionary<string, CompiledRole> compiled = inputs.Assignments.Count > 0
            ? RoleHierarchyCompiler.CompileCatalog(inputs.Catalog)
            : [];

        return Compose(organizationId, role, capabilities, inputs.Assignments, compiled, nowUtc);
    }

    /// <summary>
    /// The same rule against an already compiled catalog, so that several members compile it once. The catalog is not read
    /// for a member without assignments.
    /// </summary>
    public static EffectivePermissionSet Compose(
        OrganizationId organizationId,
        OrganizationRole role,
        OrganizationCapabilities capabilities,
        IReadOnlyList<MemberAssignedRole> assignments,
        Dictionary<string, CompiledRole> compiledCatalog,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(compiledCatalog);

        return assignments.Count > 0
            ? EffectivePermissionSet.FromAssignedRoles(assignments, compiledCatalog, nowUtc)
            : SystemRoleCatalog.CompileFallback(organizationId, role, capabilities);
    }
}
