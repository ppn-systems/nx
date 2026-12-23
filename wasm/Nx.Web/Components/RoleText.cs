// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Localization;
using Nx.Contracts.Identity.Roles;
using Nx.Web.ViewModels.Screens;

namespace Nx.Web.Components;

/// <summary>The words for a role, see <see cref="RoleNaming"/>.</summary>
internal static class RoleText
{
    public static string Name(IStringLocalizer<Strings> l, OrganizationRoleDefinitionWire role)
        => RoleNaming.Of(role, key => l[key].Value);

    public static string Name(IStringLocalizer<Strings> l, string slug, IReadOnlyList<OrganizationRoleDefinitionWire> roles)
        => RoleNaming.Of(slug, roles, key => l[key].Value);

    public static string List(IStringLocalizer<Strings> l, IEnumerable<string> slugs, IReadOnlyList<OrganizationRoleDefinitionWire> roles)
        => string.Join(", ", slugs.Select(slug => Name(l, slug, roles)));
}
