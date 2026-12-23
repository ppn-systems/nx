// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// What the signed-in member can grant, as far as the portal can tell. It only decides what is offered; the server
/// checks every command again.
/// </summary>
/// <param name="Can">The member's permission check.</param>
/// <param name="IsStandingOwner">The member holds the owner role, which may grant anything.</param>
/// <param name="Priority">The member's highest role priority, or null when the portal could not read it.</param>
public sealed record RoleAuthority(Func<string, bool> Can, bool IsStandingOwner, short? Priority)
{
    /// <summary>Returns whether a role of <paramref name="priority"/> is below the member (true when unknown).</summary>
    public bool Outranks(int priority) => this.IsStandingOwner || this.Priority is not { } own || priority < own;

    /// <summary>Returns whether the member can put <paramref name="entry"/> into a role.</summary>
    public bool CanGrant(string entry)
    {
        if (this.IsStandingOwner)
        {
            return true;
        }

        // Only an owner holds "*"; holding every node one by one is not the same to the server.
        if (entry == PermissionCatalog.Everything)
        {
            return false;
        }

        List<string> nodes = PermissionCatalog.Expand(entry);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (!this.Can(nodes[i]))
            {
                return false;
            }
        }

        return nodes.Count > 0 || this.Can(entry);
    }

    /// <summary>Returns whether the member holds everything <paramref name="role"/> and its parents grant.</summary>
    public bool CanGrantRole(OrganizationRoleDefinitionWire role, IReadOnlyList<OrganizationRoleDefinitionWire> roles)
    {
        ArgumentNullException.ThrowIfNull(role);
        foreach (OrganizationRoleDefinitionWire part in RoleCompiler.Closure(role.Slug, roles))
        {
            foreach (string entry in part.Permissions)
            {
                if (!this.CanGrant(entry))
                {
                    return false;
                }
            }
        }

        return true;
    }
}
