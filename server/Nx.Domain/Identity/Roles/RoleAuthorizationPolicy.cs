// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Pure domain RBAC anti-escalation, strict-priority authority, and role-assignment policy.
/// </summary>
public static class RoleAuthorizationPolicy
{
    /// <summary>Minimum allowed priority for a custom organization role.</summary>
    public const short MinCustomRolePriority = 1;

    /// <summary>Maximum allowed priority for a custom organization role (below standing owner priority 255).</summary>
    public const short MaxCustomRolePriority = 254;

    /// <summary>Maximum number of roles that can be assigned to one member in a single request.</summary>
    public const int MaxRolesPerMember = 16;

    /// <summary>Maximum number of permission grant entries in one custom role.</summary>
    public const int MaxCustomRolePermissions = 256;

    /// <summary>Maximum number of inherited parent roles in one custom role.</summary>
    public const int MaxCustomRoleInherits = 16;

    /// <summary>
    /// Maximum number of custom roles in one organization. The whole catalog is compiled for permission decisions and listed
    /// in one reply. System roles do not count.
    /// </summary>
    public const int MaxCustomRoles = 100;

    /// <summary>
    /// Returns <see langword="true"/> when the assignments hold the owner role without an expiry. An owner role that expires
    /// does not count for the last-owner guard: once it lapses the organization would have no owner.
    /// </summary>
    public static bool KeepsPermanentOwnerRole(IReadOnlyList<MemberAssignedRole> assignedRoles)
    {
        ArgumentNullException.ThrowIfNull(assignedRoles);
        for (int i = 0; i < assignedRoles.Count; i++)
        {
            MemberAssignedRole assigned = assignedRoles[i];
            if (string.Equals(assigned.Role.Slug, SystemRoleCatalog.OwnerSlug, StringComparison.Ordinal)
                && assigned.ExpiresAtUtc is null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="permissions"/> represents a standing organization owner.</summary>
    public static bool IsStandingOwner(EffectivePermissionSet permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return permissions.MaxPriority >= 255 && permissions.HasWildcardAll;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="caller"/> strictly outranks <paramref name="targetPriority"/>
    /// (or holds standing owner authority).
    /// </summary>
    public static bool HasStrictPriorityAuthority(EffectivePermissionSet caller, short targetPriority)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return IsStandingOwner(caller) || targetPriority < caller.MaxPriority;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="caller"/> strictly outranks the target member and holds every
    /// effective permission the target holds.
    /// </summary>
    public static bool CanActOnMemberPermissions(EffectivePermissionSet caller, EffectivePermissionSet target)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(target);
        return HasStrictPriorityAuthority(caller, target.MaxPriority)
            && CallerHoldsAllEffectivePermissions(caller, target);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="role"/> carries a staff-record node, directly or inherited, or lists a
    /// file-library node. Only a standing owner grants, changes or removes such a role, whatever the caller holds.
    /// </summary>
    public static bool IsOwnerOnlyRole(CompiledRole role)
    {
        ArgumentNullException.ThrowIfNull(role);
        foreach (string exact in role.ExactPermissions)
        {
            if (Permissions.IsOwnerOnlyNode(exact))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="caller"/> may grant <paramref name="targetRole"/>: holds every
    /// permission of it, and is a standing owner when only an owner may give it.
    /// </summary>
    public static bool CallerHoldsAllRolePermissions(EffectivePermissionSet caller, CompiledRole targetRole)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(targetRole);

        if (IsStandingOwner(caller))
        {
            return true;
        }

        if (IsOwnerOnlyRole(targetRole) || (targetRole.HasWildcardAll && !caller.HasWildcardAll))
        {
            return false;
        }

        foreach (string exact in targetRole.ExactPermissions)
        {
            if (!caller.HasPermission(exact))
            {
                return false;
            }
        }

        for (int i = 0; i < targetRole.WildcardPrefixes.Length; i++)
        {
            string prefix = targetRole.WildcardPrefixes[i];
            foreach (string known in Permissions.AllNodes)
            {
                if (!Permissions.IsSensitiveExplicitOnly(known)
                    && known.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && !caller.HasPermission(known))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="caller"/> holds every effective permission of <paramref name="targetEffective"/>.
    /// </summary>
    public static bool CallerHoldsAllEffectivePermissions(
        EffectivePermissionSet caller,
        EffectivePermissionSet targetEffective)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(targetEffective);

        if (IsStandingOwner(caller))
        {
            return true;
        }

        if (targetEffective.HasWildcardAll && !caller.HasWildcardAll)
        {
            return false;
        }

        for (int i = 0; i < targetEffective.FlattenedPermissions.Length; i++)
        {
            if (!caller.HasPermission(targetEffective.FlattenedPermissions[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Validates and resolves requested role slugs and optional expiration timestamps against caller authority.
    /// </summary>
    public static AssignableRolesResolution ResolveAssignableRoles(
        EffectivePermissionSet callerPermissions,
        IReadOnlyList<OrganizationRoleDefinition> catalog,
        IReadOnlyList<string> requestedSlugs,
        IReadOnlyList<DateTimeOffset?>? requestedExpiresAtUtc,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(callerPermissions);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(requestedSlugs);

        if (requestedSlugs.Count > MaxRolesPerMember)
        {
            return AssignableRolesResolution.Rejected(OpStatus.Invalid);
        }

        bool hasExpiryArray = requestedExpiresAtUtc is { Count: > 0 };
        if (requestedExpiresAtUtc is { Count: > 0 } expiryCheck && expiryCheck.Count != requestedSlugs.Count)
        {
            return AssignableRolesResolution.Rejected(OpStatus.Invalid);
        }

        Dictionary<string, CompiledRole> compiledCatalog = RoleHierarchyCompiler.CompileCatalog(catalog);
        List<MemberRoleAssignment> assignments = [];
        List<MemberAssignedRole> assignedRoles = [];
        HashSet<RoleId> seen = [];

        for (int i = 0; i < requestedSlugs.Count; i++)
        {
            string slug = IdentityValidationPolicy.NormalizeSlug(requestedSlugs[i]);
            OrganizationRoleDefinition? match = FindRoleBySlug(catalog, slug);
            if (match is null)
            {
                return AssignableRolesResolution.Rejected(OpStatus.Invalid);
            }

            DateTimeOffset? expiresAt = hasExpiryArray && requestedExpiresAtUtc is { } expiries ? expiries[i] : null;
            if (expiresAt is { } exp && exp <= nowUtc)
            {
                return AssignableRolesResolution.Rejected(OpStatus.Invalid);
            }

            if (!HasStrictPriorityAuthority(callerPermissions, match.Priority)
                || !CallerHoldsAllRolePermissions(callerPermissions, compiledCatalog[match.Slug]))
            {
                return AssignableRolesResolution.Rejected(OpStatus.Forbidden);
            }

            if (seen.Add(match.Id))
            {
                assignments.Add(new MemberRoleAssignment(match.Id, expiresAt));
                assignedRoles.Add(new MemberAssignedRole(match, expiresAt));
            }
        }

        if (assignments.Count == 0)
        {
            return AssignableRolesResolution.Rejected(OpStatus.Invalid);
        }

        EffectivePermissionSet effective = EffectivePermissionSet.FromAssignedRoles(assignedRoles, compiledCatalog, nowUtc);
        return new AssignableRolesResolution(OpStatus.Ok, assignments, assignedRoles, effective);
    }

    /// <summary>Finds a role definition by its case-insensitive slug.</summary>
    public static OrganizationRoleDefinition? FindRoleBySlug(IReadOnlyList<OrganizationRoleDefinition> roles, string slug)
    {
        ArgumentNullException.ThrowIfNull(roles);
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, slug, StringComparison.OrdinalIgnoreCase))
            {
                return roles[i];
            }
        }

        return null;
    }
}
