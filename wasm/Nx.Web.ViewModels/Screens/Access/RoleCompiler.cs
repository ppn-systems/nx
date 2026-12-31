// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>What roles allow, worked out from the role list the way the server compiles it.</summary>
public static class RoleCompiler
{
    /// <summary>
    /// Every permission of a role made of <paramref name="own"/> entries that inherits <paramref name="inherits"/>.
    /// Combined entries are expanded to the known nodes; one that covers no known node is kept as written.
    /// </summary>
    public static Dictionary<string, PermissionSource> Effective(
        IEnumerable<string> own,
        IEnumerable<string> inherits,
        IReadOnlyList<OrganizationRoleDefinitionWire> roles)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(inherits);
        ArgumentNullException.ThrowIfNull(roles);
        Dictionary<string, PermissionSource> result = new(StringComparer.Ordinal);
        foreach (string entry in own)
        {
            foreach (string node in Nodes(entry))
            {
                result[node] = new PermissionSource(true, null);
            }
        }

        foreach (string parent in inherits)
        {
            foreach (OrganizationRoleDefinitionWire role in Closure(parent, roles))
            {
                foreach (string entry in role.Permissions)
                {
                    foreach (string node in Nodes(entry))
                    {
                        // The server gives a file library node only to a role that lists it itself.
                        if (!PermissionCatalog.IsFileLibrary(node))
                        {
                            _ = result.TryAdd(node, new PermissionSource(false, parent));
                        }
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Every permission of <paramref name="role"/>.</summary>
    public static Dictionary<string, PermissionSource> Effective(
        OrganizationRoleDefinitionWire role,
        IReadOnlyList<OrganizationRoleDefinitionWire> roles)
    {
        ArgumentNullException.ThrowIfNull(role);
        return Effective(role.Permissions, role.Inherits, roles);
    }

    /// <summary>The role named <paramref name="slug"/> and every role it inherits from.</summary>
    public static List<OrganizationRoleDefinitionWire> Closure(
        string slug,
        IReadOnlyList<OrganizationRoleDefinitionWire> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        List<OrganizationRoleDefinitionWire> result = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        Queue<string> next = new([slug]);
        while (next.TryDequeue(out string? current))
        {
            if (!seen.Add(current))
            {
                continue;
            }

            for (int i = 0; i < roles.Count; i++)
            {
                if (roles[i].Slug == current)
                {
                    result.Add(roles[i]);
                    foreach (string parent in roles[i].Inherits)
                    {
                        next.Enqueue(parent);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>The slug itself and every role that inherits from it, directly or through others.</summary>
    public static HashSet<string> SelfAndDependents(string slug, List<OrganizationRoleDefinitionWire> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        HashSet<string> result = new(StringComparer.Ordinal) { slug };
        for (int i = 0; i < roles.Count; i++)
        {
            foreach (OrganizationRoleDefinitionWire ancestor in Closure(roles[i].Slug, roles))
            {
                if (ancestor.Slug == slug)
                {
                    _ = result.Add(roles[i].Slug);
                }
            }
        }

        return result;
    }

    private static List<string> Nodes(string entry)
    {
        List<string> nodes = PermissionCatalog.Expand(entry);
        return nodes.Count == 0 ? [entry] : nodes;
    }
}
