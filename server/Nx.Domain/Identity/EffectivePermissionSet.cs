// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Nx.Domain.Identity;

/// <summary>
/// Immutable O(1) effective RBAC snapshot compiled from all roles assigned to a member in an organization.
/// </summary>
public sealed class EffectivePermissionSet
{
    /// <summary>Empty unauthenticated permission set (grants nothing).</summary>
    public static EffectivePermissionSet Empty { get; } = new(
        [],
        0,
        TransportAuthorityTier.Guest,
        false,
        FrozenSet<string>.Empty,
        [],
        [],
        null);

    private EffectivePermissionSet(
        ImmutableArray<string> roleSlugs,
        short maxPriority,
        TransportAuthorityTier authorityTier,
        bool hasWildcardAll,
        FrozenSet<string> exactPermissions,
        ImmutableArray<string> wildcardPrefixes,
        ImmutableArray<string> flattenedKnownPermissions,
        DateTimeOffset? earliestExpiryUtc)
    {
        this.RoleSlugs = roleSlugs;
        this.MaxPriority = maxPriority;
        this.AuthorityTier = authorityTier;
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
    public TransportAuthorityTier AuthorityTier { get; }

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

        Dictionary<string, CompiledRole> compiledCatalog = RoleHierarchyCompiler.CompileCatalog(organizationCatalog);
        List<string> slugs = new(live.Count);
        short maxPriority = 0;
        TransportAuthorityTier maxTier = TransportAuthorityTier.Guest;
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

    /// <summary>Maps a priority rank to the corresponding coarse <see cref="TransportAuthorityTier"/>.</summary>
    public static TransportAuthorityTier MapPriorityToAuthorityTier(short priority)
        => priority switch
        {
            >= 255 => TransportAuthorityTier.Owner,
            >= 225 => TransportAuthorityTier.SystemAdministrator,
            >= 200 => TransportAuthorityTier.TenantAdministrator,
            >= 150 => TransportAuthorityTier.Supervisor,
            >= 50 => TransportAuthorityTier.User,
            >= 30 => TransportAuthorityTier.ReadOnly,
            _ => TransportAuthorityTier.Guest,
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

    /// <summary>Projects a coarse legacy <see cref="OrganizationRole"/> for summary wire compatibility.</summary>
    public OrganizationRole ToSummaryRole()
        => this.AuthorityTier switch
        {
            TransportAuthorityTier.Owner => OrganizationRole.Owner,
            TransportAuthorityTier.SystemAdministrator or TransportAuthorityTier.TenantAdministrator => OrganizationRole.Admin,
            TransportAuthorityTier.Guest => OrganizationRole.Guest,
            TransportAuthorityTier.Supervisor or TransportAuthorityTier.User or TransportAuthorityTier.ReadOnly => OrganizationRole.Member,
            _ => OrganizationRole.Member,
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
