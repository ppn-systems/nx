// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using Nalix.Abstractions.Security;
using Nx.Contracts.Identity.Roles;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Immutable O(1) effective RBAC snapshot compiled from all roles assigned to a member in an organization.
/// </summary>
public sealed class EffectivePermissionSet
{
    /// <summary>Empty unauthenticated permission set (grants nothing).</summary>
    public static EffectivePermissionSet Empty { get; } = new(
        [],
        0,
        PermissionLevel.GUEST,
        false,
        FrozenSet<string>.Empty,
        [],
        [],
        null);

    private EffectivePermissionSet(
        ImmutableArray<string> roleSlugs,
        short maxPriority,
        PermissionLevel authorityTier,
        bool hasWildcardAll,
        FrozenSet<string> exactPermissions,
        ImmutableArray<string> wildcardPrefixes,
        ImmutableArray<string> flattenedKnownPermissions,
        DateTimeOffset? earliestExpiryUtc)
    {
        this.RoleSlugs = roleSlugs;
        this.MaxPriority = maxPriority;
        this.AuthorityTier = authorityTier < PermissionLevel.GUEST ? PermissionLevel.GUEST : authorityTier;
        this.HasWildcardAll = hasWildcardAll;
        this.ExactPermissions = exactPermissions;
        this.WildcardPrefixes = wildcardPrefixes;
        this.FlattenedPermissions = flattenedKnownPermissions;
        this.EarliestExpiryUtc = earliestExpiryUtc;
    }

    /// <summary>Assigned role slugs sorted deterministically.</summary>
    public ImmutableArray<string> RoleSlugs { get; }

    /// <summary>Highest numeric priority across assigned roles (used for anti-escalation checks).</summary>
    public short MaxPriority { get; }

    /// <summary>Highest Nalix transport tier across assigned roles.</summary>
    public PermissionLevel AuthorityTier { get; }

    /// <summary>True if any assigned role grants <c>*</c>.</summary>
    public bool HasWildcardAll { get; }

    /// <summary>Exact permission nodes granted across all assigned roles.</summary>
    public FrozenSet<string> ExactPermissions { get; }

    /// <summary>Wildcard prefixes granted across all assigned roles.</summary>
    public ImmutableArray<string> WildcardPrefixes { get; }

    /// <summary>Materialized list of all effective permission nodes (for wire replies and UI gating).</summary>
    public ImmutableArray<string> FlattenedPermissions { get; }

    /// <summary>Earliest UTC expiration instant across live time-boxed role assignments, or <see langword="null"/> if all are permanent.</summary>
    public DateTimeOffset? EarliestExpiryUtc { get; }

    /// <summary>Returns <see langword="true"/> when at least one time-boxed assignment has reached its expiration at <paramref name="nowUtc"/>.</summary>
    public bool HasExpiredAssignmentAt(DateTimeOffset nowUtc)
        => this.EarliestExpiryUtc is { } exp && nowUtc >= exp;

    /// <summary>Compiles zero or more <see cref="OrganizationRoleDefinition"/> records into an effective snapshot.</summary>
    public static EffectivePermissionSet FromDefinitions(IReadOnlyList<OrganizationRoleDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        if (definitions.Count == 0)
        {
            return Empty;
        }

        MemberAssignedRole[] permanent = new MemberAssignedRole[definitions.Count];
        for (int i = 0; i < definitions.Count; i++)
        {
            permanent[i] = new MemberAssignedRole(definitions[i], null);
        }

        return FromAssignedRoles(permanent, definitions, DateTimeOffset.MinValue);
    }

    /// <summary>
    /// Compiles live <see cref="MemberAssignedRole"/> entries at <paramref name="nowUtc"/> against
    /// <paramref name="organizationCatalog"/>, flattening inherited permissions and tracking <see cref="EarliestExpiryUtc"/>.
    /// </summary>
    public static EffectivePermissionSet FromAssignedRoles(
        IReadOnlyList<MemberAssignedRole> assignments,
        IReadOnlyList<OrganizationRoleDefinition> organizationCatalog,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(organizationCatalog);

        return FromAssignedRoles(assignments, RoleHierarchyCompiler.CompileCatalog(organizationCatalog), nowUtc);
    }

    /// <summary>
    /// Same as <see cref="FromAssignedRoles(IReadOnlyList{MemberAssignedRole}, IReadOnlyList{OrganizationRoleDefinition}, DateTimeOffset)"/>
    /// but against an already compiled catalog, so a batch of members compiles the catalog once.
    /// </summary>
    public static EffectivePermissionSet FromAssignedRoles(
        IReadOnlyList<MemberAssignedRole> assignments,
        Dictionary<string, CompiledRole> compiledCatalog,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(compiledCatalog);

        List<MemberAssignedRole> live = [];
        DateTimeOffset? earliestExpiry = null;

        for (int i = 0; i < assignments.Count; i++)
        {
            MemberAssignedRole assignment = assignments[i];
            if (!assignment.IsLiveAt(nowUtc))
            {
                continue;
            }

            live.Add(assignment);
            if (assignment.ExpiresAtUtc is { } exp
                && (earliestExpiry is null || exp < earliestExpiry.Value))
            {
                earliestExpiry = exp;
            }
        }

        if (live.Count == 0)
        {
            return Empty;
        }

        List<string> slugs = new(live.Count);
        short maxPriority = 0;
        PermissionLevel maxTier = PermissionLevel.GUEST;
        bool hasWildcardAll = false;
        HashSet<string> exact = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> prefixes = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < live.Count; i++)
        {
            OrganizationRoleDefinition roleDef = live[i].Role;
            CompiledRole compiled = compiledCatalog.TryGetValue(roleDef.Slug, out CompiledRole? catalogCompiled)
                ? catalogCompiled
                : CompiledRole.Compile(roleDef);

            slugs.Add(compiled.Slug);

            if (compiled.Priority > maxPriority)
            {
                maxPriority = compiled.Priority;
            }

            if (compiled.AuthorityTier > maxTier)
            {
                maxTier = compiled.AuthorityTier;
            }

            if (compiled.HasWildcardAll)
            {
                hasWildcardAll = true;
            }

            foreach (string node in compiled.ExactPermissions)
            {
                _ = exact.Add(node);
            }

            for (int j = 0; j < compiled.WildcardPrefixes.Length; j++)
            {
                _ = prefixes.Add(compiled.WildcardPrefixes[j]);
            }
        }

        slugs.Sort(StringComparer.Ordinal);
        FrozenSet<string> exactSet = exact.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        ImmutableArray<string> prefixArray = [.. prefixes];

        List<string> flattened = [];
        foreach (string known in Permissions.AllNodes)
        {
            if (EvaluateCore(known, hasWildcardAll, exactSet, prefixArray))
            {
                flattened.Add(known);
            }
        }

        flattened.Sort(StringComparer.Ordinal);

        return new EffectivePermissionSet(
            [.. slugs],
            maxPriority,
            maxTier,
            hasWildcardAll,
            exactSet,
            prefixArray,
            [.. flattened],
            earliestExpiry);
    }

    /// <summary>Maps a priority rank to the corresponding coarse <see cref="PermissionLevel"/>.</summary>
    public static PermissionLevel MapPriorityToAuthorityTier(short priority)
        => priority switch
        {
            >= 255 => PermissionLevel.OWNER,
            >= 225 => PermissionLevel.SYSTEM_ADMINISTRATOR,
            >= 200 => PermissionLevel.TENANT_ADMINISTRATOR,
            >= 150 => PermissionLevel.SUPERVISOR,
            >= 50 => PermissionLevel.USER,
            >= 30 => PermissionLevel.READ_ONLY,
            _ => PermissionLevel.GUEST,
        };

    /// <summary>Evaluates whether this effective set grants <paramref name="permissionNode"/> in O(1).</summary>
    public bool HasPermission(string permissionNode)
    {
        if (string.IsNullOrWhiteSpace(permissionNode))
        {
            return false;
        }

        return EvaluateCore(permissionNode, this.HasWildcardAll, this.ExactPermissions, this.WildcardPrefixes);
    }

    /// <summary>
    /// True when <see cref="ToSummaryRole"/> is Admin or Owner (the value <c>RequestContext.Role</c> is built from;
    /// includes custom roles at priority 200 or above).
    /// </summary>
    public bool IsOrganizationAdminOrOwner => this.ToSummaryRole() is OrganizationRole.Admin or OrganizationRole.Owner;

    /// <summary>Projects a coarse legacy <see cref="OrganizationRole"/> for summary wire compatibility.</summary>
    public OrganizationRole ToSummaryRole()
        => this.AuthorityTier switch
        {
            PermissionLevel.OWNER => OrganizationRole.Owner,
            PermissionLevel.SYSTEM_ADMINISTRATOR or PermissionLevel.TENANT_ADMINISTRATOR => OrganizationRole.Admin,
            PermissionLevel.SUPERVISOR or PermissionLevel.USER or PermissionLevel.READ_ONLY => OrganizationRole.Member,
            PermissionLevel.NONE or PermissionLevel.POW_VERIFIED or PermissionLevel.ESTABLISHED or PermissionLevel.OBSERVER or PermissionLevel.GUEST or _ => OrganizationRole.Guest,
        };

    /// <summary>Projects coarse legacy <see cref="OrganizationCapabilities"/> for summary wire compatibility.</summary>
    public OrganizationCapabilities ToSummaryCapabilities()
    {
        OrganizationCapabilities caps = OrganizationCapabilities.None;

        if (this.HasPermission(Permissions.ComplianceOverseeRead))
        {
            caps |= OrganizationCapabilities.Oversee;
        }

        if (this.HasPermission(Permissions.OmnichannelConversationHandle))
        {
            caps |= OrganizationCapabilities.OmniAgent;
        }

        if (this.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            caps |= OrganizationCapabilities.OmniSupervisor;
        }

        if (this.HasPermission(Permissions.ComplianceExport))
        {
            caps |= OrganizationCapabilities.ComplianceExport;
        }

        return caps;
    }

    private static bool EvaluateCore(
        string permissionNode,
        bool hasWildcardAll,
        FrozenSet<string> exactPermissions,
        ImmutableArray<string> wildcardPrefixes)
    {
        if (exactPermissions.Contains(permissionNode))
        {
            return true;
        }

        if (Permissions.IsSensitiveExplicitOnly(permissionNode))
        {
            return false;
        }

        if (hasWildcardAll)
        {
            return true;
        }

        for (int i = 0; i < wildcardPrefixes.Length; i++)
        {
            if (permissionNode.StartsWith(wildcardPrefixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
