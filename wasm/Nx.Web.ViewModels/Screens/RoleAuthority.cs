// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// What the signed-in member can expect the server to allow on accounts and roles: it outranks them and holds what they
/// hold. Only used to show; the server decides. When the roles are unknown everything is offered.
/// </summary>
public sealed class RoleAuthority
{
    private const short OwnerPriority = 255;

    private readonly Dictionary<string, OrganizationRoleDefinitionWire> _roles;
    private readonly Func<string, bool> _can;
    private readonly int? _priority;

    /// <summary>Initializes the authority of a caller who holds <paramref name="callerSlugs"/>.</summary>
    public RoleAuthority(IReadOnlyList<OrganizationRoleDefinitionWire> roles, IReadOnlyList<string> callerSlugs, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(callerSlugs);
        ArgumentNullException.ThrowIfNull(can);
        _roles = roles.ToDictionary(static r => r.Slug, StringComparer.Ordinal);
        _can = can;
        OrganizationRoleDefinitionWire[] own = [.. this.Closure(callerSlugs)];
        _priority = own.Length == 0 ? null : own.Max(static r => r.Priority);
    }

    /// <summary>Returns whether an account holding <paramref name="slugs"/> can be changed by the caller.</summary>
    public bool Outranks(IReadOnlyList<string> slugs)
    {
        if (_priority is null || (_priority >= OwnerPriority && _can("*")))
        {
            return true;
        }

        // Wildcard grants are left to the server.
        return this.Closure(slugs).All(r => r.Priority < _priority
            && r.Permissions.All(p => p.EndsWith('*') || _can(p)));
    }

    private IEnumerable<OrganizationRoleDefinitionWire> Closure(IReadOnlyList<string> slugs)
    {
        Stack<string> pending = new(slugs);
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (pending.TryPop(out string? slug))
        {
            if (seen.Add(slug) && _roles.TryGetValue(slug, out OrganizationRoleDefinitionWire? role))
            {
                foreach (string parent in role.Inherits)
                {
                    pending.Push(parent);
                }

                yield return role;
            }
        }
    }
}
