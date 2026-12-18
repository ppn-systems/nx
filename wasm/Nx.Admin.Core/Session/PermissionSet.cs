// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity;

namespace Nx.Admin.Core.Session;

/// <summary>
/// Effective permission nodes of the signed-in member with wildcard (<c>*</c> and <c>prefix.*</c>) evaluation.
/// Held in memory only; never persisted.
/// </summary>
public sealed class PermissionSet
{
    /// <summary>An empty set that grants nothing.</summary>
    public static readonly PermissionSet Empty = new([]);

    private readonly HashSet<string> _exact = new(StringComparer.Ordinal);
    private readonly List<string> _prefixes = [];
    private readonly bool _all;

    /// <summary>Initializes a set from permission node strings.</summary>
    public PermissionSet(IEnumerable<string> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        foreach (string node in nodes)
        {
            if (string.Equals(node, "*", StringComparison.Ordinal))
            {
                _all = true;
            }
            else if (node.EndsWith(".*", StringComparison.Ordinal))
            {
                _prefixes.Add(node[..^1]);
            }
            else
            {
                _ = _exact.Add(node);
            }
        }
    }

    /// <summary>Gets a value indicating whether the set grants nothing at all.</summary>
    public bool IsEmpty => !_all && _exact.Count == 0 && _prefixes.Count == 0;

    /// <summary>Returns whether <paramref name="node"/> is granted.</summary>
    public bool Has(string node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_all || _exact.Contains(node))
        {
            return true;
        }

        for (int i = 0; i < _prefixes.Count; i++)
        {
            if (node.StartsWith(_prefixes[i], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether any administration node (member, role, audit) is granted.</summary>
    public bool HasAdminAccess()
    {
        for (int i = 0; i < AdminPermissions.AccessNodes.Length; i++)
        {
            if (this.Has(AdminPermissions.AccessNodes[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds the set of a member that holds <paramref name="roleSlug"/>, following role inheritance in <paramref name="roles"/>.
    /// </summary>
    public static PermissionSet FromRole(string roleSlug, IReadOnlyList<OrganizationRoleDefinitionWire> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        List<string> nodes = [];
        HashSet<string> visited = new(StringComparer.Ordinal);
        Collect(roleSlug, roles, visited, nodes);
        return new PermissionSet(nodes);
    }

    /// <summary>Maps the legacy coarse <see cref="OrganizationRole"/> to its system role slug.</summary>
    public static string SlugOf(OrganizationRole role)
        => role switch
        {
            OrganizationRole.Owner => "owner",
            OrganizationRole.Admin => "admin",
            OrganizationRole.Member => "member",
            OrganizationRole.Guest => "guest",
            _ => "guest",
        };

    private static void Collect(
        string slug,
        IReadOnlyList<OrganizationRoleDefinitionWire> roles,
        HashSet<string> visited,
        List<string> nodes)
    {
        if (!visited.Add(slug))
        {
            return;
        }

        for (int i = 0; i < roles.Count; i++)
        {
            OrganizationRoleDefinitionWire role = roles[i];
            if (!string.Equals(role.Slug, slug, StringComparison.Ordinal))
            {
                continue;
            }

            nodes.AddRange(role.Permissions);
            for (int j = 0; j < role.Inherits.Length; j++)
            {
                Collect(role.Inherits[j], roles, visited, nodes);
            }

            return;
        }
    }
}
