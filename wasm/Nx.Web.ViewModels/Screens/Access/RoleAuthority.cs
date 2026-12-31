// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>
/// What the signed-in member can expect the server to allow on roles and on other accounts, worked out from the role
/// list the way the server does it: it must outrank them and hold what they hold. It only decides what is offered; the
/// server checks every command again. While the member's own roles are unknown, rank blocks nothing.
/// </summary>
public sealed class RoleAuthority
{
    private const short OwnerPriority = 255;

    private readonly IReadOnlyList<OrganizationRoleDefinitionWire> _roles;
    private readonly Func<string, bool> _can;
    private readonly bool _holdsEverything;

    /// <summary>Initializes the authority of a caller who holds <paramref name="callerSlugs"/>.</summary>
    public RoleAuthority(IReadOnlyList<OrganizationRoleDefinitionWire> roles, IReadOnlyList<string> callerSlugs, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(callerSlugs);
        ArgumentNullException.ThrowIfNull(can);
        _roles = roles;
        _can = can;
        this.Priority = this.HighestPriority(callerSlugs);

        // The permission list the server sends names nodes only, so "*" is read from the caller's roles.
        _holdsEverything = callerSlugs.SelectMany(s => RoleCompiler.Closure(s, roles))
            .Any(static r => r.Permissions.Contains(PermissionCatalog.Everything));
    }

    /// <summary>Gets the caller's highest role priority, or null when the portal could not read it.</summary>
    public short? Priority { get; }

    /// <summary>Gets a value indicating whether the caller is a standing owner, whom the server refuses nothing here.</summary>
    public bool IsStandingOwner => this.Priority >= OwnerPriority && _holdsEverything;

    /// <summary>Returns whether a role of <paramref name="priority"/> is below the caller.</summary>
    public bool Outranks(int priority) => this.IsStandingOwner || this.Priority is not { } own || priority < own;

    /// <summary>Returns whether the caller can put <paramref name="entry"/> into a role.</summary>
    public bool CanGrant(string entry)
        => this.IsStandingOwner || (!PermissionCatalog.IsOwnerOnly(entry) && this.Holds(entry));

    /// <summary>Returns whether <paramref name="role"/> or a parent of it carries a node only an owner grants.</summary>
    public bool IsOwnerOnlyRole(OrganizationRoleDefinitionWire role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return RoleCompiler.Closure(role.Slug, _roles).Any(static r => r.Permissions.Any(PermissionCatalog.IsOwnerOnly));
    }

    /// <summary>Returns whether the caller holds everything <paramref name="role"/> and its parents grant, and may grant it.</summary>
    public bool CanGrantRole(OrganizationRoleDefinitionWire role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return (this.IsStandingOwner || !this.IsOwnerOnlyRole(role))
            && this.HoldsAll(RoleCompiler.Closure(role.Slug, _roles));
    }

    /// <summary>Returns whether an account may keep or get exactly <paramref name="slugs"/> from the caller.</summary>
    public bool CanGive(IReadOnlyList<string> slugs)
    {
        ArgumentNullException.ThrowIfNull(slugs);
        return this.CanActOn(slugs)
            && (this.IsStandingOwner || !_roles.Any(r => slugs.Contains(r.Slug) && this.IsOwnerOnlyRole(r)));
    }

    /// <summary>Returns whether an account holding <paramref name="slugs"/> can be changed by the caller.</summary>
    public bool CanActOn(IReadOnlyList<string> slugs)
    {
        ArgumentNullException.ThrowIfNull(slugs);
        return this.Priority is null
            || (this.Outranks(this.HighestPriority(slugs) ?? 0)
                && this.HoldsAll(slugs.SelectMany(s => RoleCompiler.Closure(s, _roles))));
    }

    // Whether the caller holds what the entry stands for, whoever may grant it.
    private bool Holds(string entry)
    {
        if (this.IsStandingOwner)
        {
            return true;
        }

        // Holding every node one by one is not holding "*" to the server.
        if (entry == PermissionCatalog.Everything)
        {
            return _holdsEverything;
        }

        List<string> nodes = PermissionCatalog.Expand(entry);
        return nodes.Count == 0 ? _can(entry) : nodes.TrueForAll(n => _can(n));
    }

    private bool HoldsAll(IEnumerable<OrganizationRoleDefinitionWire> parts)
        => parts.All(r => r.Permissions.All(this.Holds));

    // The server ranks a member by the assigned roles themselves, not by what those inherit.
    private short? HighestPriority(IReadOnlyList<string> slugs)
        => _roles.Where(r => slugs.Contains(r.Slug)).Max(static r => (short?)r.Priority);
}
