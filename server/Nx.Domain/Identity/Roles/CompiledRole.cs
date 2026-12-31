// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using Nalix.Abstractions.Security;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Pre-flattened O(1), Native AOT-safe RBAC role evaluator compiled from <see cref="OrganizationRoleDefinition"/>.
/// </summary>
public sealed class CompiledRole
{
    /// <summary>Initializes a new <see cref="CompiledRole"/>.</summary>
    public CompiledRole(
        RoleId id,
        string slug,
        short priority,
        PermissionLevel authorityTier,
        bool hasWildcardAll,
        FrozenSet<string> exactPermissions,
        ImmutableArray<string> wildcardPrefixes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(exactPermissions);

        this.Id = id;
        this.Slug = slug;
        this.Priority = priority;
        this.AuthorityTier = authorityTier;
        this.HasWildcardAll = hasWildcardAll;
        this.ExactPermissions = exactPermissions;
        this.WildcardPrefixes = wildcardPrefixes;
    }

    /// <summary>Role identifier.</summary>
    public RoleId Id { get; }

    /// <summary>Canonical lowercase role slug.</summary>
    public string Slug { get; }

    /// <summary>Numeric priority rank used for anti-escalation checks.</summary>
    public short Priority { get; }

    /// <summary>Coarse Nalix transport authority tier.</summary>
    public PermissionLevel AuthorityTier { get; }

    /// <summary>True when this role carries the <c>*</c> wildcard.</summary>
    public bool HasWildcardAll { get; }

    /// <summary>Flattened exact permission nodes.</summary>
    public FrozenSet<string> ExactPermissions { get; }

    /// <summary>Flattened dot-terminated wildcard prefixes (e.g. <c>"chat.channel."</c>).</summary>
    public ImmutableArray<string> WildcardPrefixes { get; }

    /// <summary>Compiles an <see cref="OrganizationRoleDefinition"/> into an O(1) evaluator.</summary>
    public static CompiledRole Compile(OrganizationRoleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        bool hasWildcardAll = false;
        HashSet<string> exact = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> prefixes = new(StringComparer.OrdinalIgnoreCase);

        RoleHierarchyCompiler.CollectPermissionRules(definition.Permissions, exact, prefixes, ref hasWildcardAll);

        return new CompiledRole(
            definition.Id,
            definition.Slug.Trim().ToLowerInvariant(),
            definition.Priority,
            definition.AuthorityTier,
            hasWildcardAll,
            exact.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            [.. prefixes]);
    }
}
