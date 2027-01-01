// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Native AOT-safe DAG validator and recursive permission flattener for <see cref="OrganizationRoleDefinition.Inherits"/>.
/// </summary>
public static class RoleHierarchyCompiler
{
    /// <summary>
    /// Validates that <paramref name="candidateInherits"/> references existing roles in <paramref name="existingCatalog"/>
    /// without duplicates, self-references, or inheritance cycles.
    /// </summary>
    public static bool TryValidateCandidate(
        IReadOnlyList<OrganizationRoleDefinition> existingCatalog,
        string candidateSlug,
        IReadOnlyList<string> candidateInherits)
    {
        ArgumentNullException.ThrowIfNull(existingCatalog);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateSlug);
        ArgumentNullException.ThrowIfNull(candidateInherits);

        string normalizedCandidate = candidateSlug.Trim().ToLowerInvariant();
        Dictionary<string, IReadOnlyList<string>> adjacency = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < existingCatalog.Count; i++)
        {
            OrganizationRoleDefinition role = existingCatalog[i];
            adjacency[role.Slug] = role.Inherits;
        }

        List<string> normalizedParents = new(candidateInherits.Count);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < candidateInherits.Count; i++)
        {
            string parentSlug = candidateInherits[i]?.Trim().ToLowerInvariant() ?? string.Empty;
            if (parentSlug.Length == 0
                || string.Equals(parentSlug, normalizedCandidate, StringComparison.OrdinalIgnoreCase)
                || !adjacency.ContainsKey(parentSlug)
                || !seen.Add(parentSlug))
            {
                return false;
            }

            normalizedParents.Add(parentSlug);
        }

        adjacency[normalizedCandidate] = normalizedParents;

        Dictionary<string, int> state = new(StringComparer.OrdinalIgnoreCase);
        foreach (string slug in adjacency.Keys)
        {
            if (HasCycleDfs(slug, adjacency, state))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Compiles every role in <paramref name="catalog"/> into an O(1) <see cref="CompiledRole"/>
    /// with all inherited permissions flattened.
    /// </summary>
    public static Dictionary<string, CompiledRole> CompileCatalog(IReadOnlyList<OrganizationRoleDefinition> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        Dictionary<string, OrganizationRoleDefinition> bySlug = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < catalog.Count; i++)
        {
            bySlug[catalog[i].Slug] = catalog[i];
        }

        Dictionary<string, CompiledRole> compiled = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> visiting = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < catalog.Count; i++)
        {
            _ = CompileRoleRecursive(catalog[i].Slug, bySlug, compiled, visiting);
        }

        return compiled;
    }

    /// <summary>
    /// Returns the <see cref="RoleId"/> of <paramref name="rootSlug"/> plus every role in
    /// <paramref name="catalog"/> that directly or transitively inherits from it.
    /// </summary>
    public static IReadOnlyList<RoleId> CollectTransitivelyAffectedRoleIds(
        IReadOnlyList<OrganizationRoleDefinition> catalog,
        string rootSlug)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentException.ThrowIfNullOrWhiteSpace(rootSlug);

        Dictionary<string, RoleId> slugToId = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, List<string>> childrenByParent = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < catalog.Count; i++)
        {
            OrganizationRoleDefinition role = catalog[i];
            slugToId[role.Slug] = role.Id;

            for (int j = 0; j < role.Inherits.Count; j++)
            {
                string parent = role.Inherits[j];
                if (!childrenByParent.TryGetValue(parent, out List<string>? children))
                {
                    children = [];
                    childrenByParent[parent] = children;
                }

                children.Add(role.Slug);
            }
        }

        if (!slugToId.ContainsKey(rootSlug))
        {
            return [];
        }

        List<RoleId> affectedIds = [];
        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
        Queue<string> queue = new();

        _ = visited.Add(rootSlug);
        queue.Enqueue(rootSlug);

        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            if (slugToId.TryGetValue(current, out RoleId id))
            {
                affectedIds.Add(id);
            }

            if (childrenByParent.TryGetValue(current, out List<string>? children))
            {
                for (int i = 0; i < children.Count; i++)
                {
                    if (visited.Add(children[i]))
                    {
                        queue.Enqueue(children[i]);
                    }
                }
            }
        }

        return [.. affectedIds];
    }

    /// <summary>Returns <see langword="true"/> if any role in <paramref name="catalog"/> directly inherits from <paramref name="targetSlug"/>.</summary>
    public static bool HasDirectDependents(IReadOnlyList<OrganizationRoleDefinition> catalog, string targetSlug)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetSlug);

        for (int i = 0; i < catalog.Count; i++)
        {
            OrganizationRoleDefinition role = catalog[i];
            if (string.Equals(role.Slug, targetSlug, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            for (int j = 0; j < role.Inherits.Count; j++)
            {
                if (string.Equals(role.Inherits[j], targetSlug, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasCycleDfs(
        string slug,
        Dictionary<string, IReadOnlyList<string>> adjacency,
        Dictionary<string, int> state)
    {
        if (state.TryGetValue(slug, out int currentState))
        {
            return currentState == 1;
        }

        state[slug] = 1;
        if (adjacency.TryGetValue(slug, out IReadOnlyList<string>? parents))
        {
            for (int i = 0; i < parents.Count; i++)
            {
                if (HasCycleDfs(parents[i], adjacency, state))
                {
                    return true;
                }
            }
        }

        state[slug] = 2;
        return false;
    }

    private static CompiledRole CompileRoleRecursive(
        string slug,
        Dictionary<string, OrganizationRoleDefinition> bySlug,
        Dictionary<string, CompiledRole> compiled,
        HashSet<string> visiting)
    {
        if (compiled.TryGetValue(slug, out CompiledRole? ready))
        {
            return ready;
        }

        if (!bySlug.TryGetValue(slug, out OrganizationRoleDefinition? def))
        {
            throw new InvalidDataException($"Referenced parent role '{slug}' does not exist.");
        }

        if (!visiting.Add(def.Slug))
        {
            throw new InvalidDataException($"Cyclic role inheritance detected at '{def.Slug}'.");
        }

        bool hasWildcardAll = false;
        HashSet<string> exact = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> prefixes = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < def.Inherits.Count; i++)
        {
            string parentSlug = def.Inherits[i];
            if (!bySlug.ContainsKey(parentSlug))
            {
                continue;
            }

            CompiledRole parent = CompileRoleRecursive(parentSlug, bySlug, compiled, visiting);
            if (parent.HasWildcardAll)
            {
                hasWildcardAll = true;
            }

            // A file-library node is never inherited: a role holds it only when it lists it itself.
            foreach (string node in parent.ExactPermissions.Where(static n => !Permissions.IsFileLibraryNode(n)))
            {
                _ = exact.Add(node);
            }

            for (int j = 0; j < parent.WildcardPrefixes.Length; j++)
            {
                _ = prefixes.Add(parent.WildcardPrefixes[j]);
            }
        }

        CollectPermissionRules(def.Permissions, exact, prefixes, ref hasWildcardAll);

        _ = visiting.Remove(def.Slug);

        CompiledRole result = new(
            def.Id,
            def.Slug.Trim().ToLowerInvariant(),
            def.Priority,
            def.AuthorityTier,
            hasWildcardAll,
            exact.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            [.. prefixes]);

        compiled[def.Slug] = result;
        return result;
    }

    internal static void CollectPermissionRules(
        IReadOnlyList<string> permissions,
        HashSet<string> exact,
        HashSet<string> prefixes,
        ref bool hasWildcardAll)
    {
        for (int i = 0; i < permissions.Count; i++)
        {
            string raw = permissions[i];
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string node = raw.Trim().ToLowerInvariant();
            if (string.Equals(node, Permissions.WildcardAll, StringComparison.Ordinal))
            {
                hasWildcardAll = true;
            }
            else if (node.EndsWith(".*", StringComparison.Ordinal))
            {
                _ = prefixes.Add(node[..^1]);
            }
            else
            {
                _ = exact.Add(node);
            }
        }
    }
}
