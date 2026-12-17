// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Deterministic, reflection-free permission evaluator bridging legacy <see cref="OrganizationRole"/> and
/// <see cref="OrganizationCapabilities"/> into <see cref="EffectivePermissionSet"/> checks.
/// </summary>
public static class RolePermissions
{
    /// <summary>
    /// Evaluates whether <paramref name="role"/> with <paramref name="capabilities"/> grants <paramref name="permissionNode"/>.
    /// Admins and owners do not implicitly receive <see cref="Permissions.ComplianceOverseeRead"/> unless explicitly granted.
    /// </summary>
    public static bool HasPermission(OrganizationRole role, OrganizationCapabilities capabilities, string permissionNode)
    {
        if (string.IsNullOrWhiteSpace(permissionNode))
        {
            return false;
        }

        EffectivePermissionSet effective = SystemRoleCatalog.CompileFallback(
            new OrganizationId(Guid.Empty),
            role,
            capabilities);

        return effective.HasPermission(permissionNode);
    }
}
