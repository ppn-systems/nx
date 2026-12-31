// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Localization;
using Nx.Contracts.Identity.Roles;
using Nx.Web.ViewModels.Screens.Access;

namespace Nx.Web.Components.Access;

/// <summary>The words for a role, see <see cref="RoleNaming"/>.</summary>
internal static class RoleText
{
    public static string Name(IStringLocalizer<Strings> l, OrganizationRoleDefinitionWire role)
        => RoleNaming.Of(role, key => l[key].Value);

    public static string Name(IStringLocalizer<Strings> l, string slug, IReadOnlyList<OrganizationRoleDefinitionWire> roles)
        => RoleNaming.Of(slug, roles, key => l[key].Value);

    /// <summary>What a role is for, made from the areas of the permissions it holds: the server stores no description.</summary>
    public static string Purpose(IStringLocalizer<Strings> l, OrganizationRoleDefinitionWire role, IReadOnlyList<OrganizationRoleDefinitionWire> roles)
    {
        if (RoleCompiler.Closure(role.Slug, roles).Any(static r => r.Permissions.Contains(PermissionCatalog.Everything)))
        {
            return l["Roles_Purpose_All"].Value;
        }

        // Every account has its own-account rights, so they tell no role from another.
        string[] areas =
        [
            .. PermissionGroup.Arrange(RoleCompiler.Effective(role, roles).Keys)
                .Where(static g => g.Key is not ("account" or PermissionCatalog.CombinedGroup or PermissionCatalog.OtherGroup))
                .Select(g => l[g.TitleKey].Value),
        ];
        return areas.Length == 0 ? l["Roles_Purpose_None"].Value : string.Join(", ", areas);
    }

    public static string List(IStringLocalizer<Strings> l, IEnumerable<string> slugs, IReadOnlyList<OrganizationRoleDefinitionWire> roles)
        => string.Join(", ", slugs.Select(slug => Name(l, slug, roles)));
}
