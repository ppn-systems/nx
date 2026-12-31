// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>
/// The name a role is shown under. A system role is stored with an English name, so the portal names it by its slug; a
/// custom role keeps the name its administrator typed.
/// </summary>
public static class RoleNaming
{
    /// <summary>The slugs of the system roles that have a name of their own in the portal.</summary>
    public static IReadOnlyList<string> SystemSlugs { get; } =
        ["owner", "admin", "supervisor", "auditor", "omni-agent", "member", "read-only", "guest"];

    // What system roles are shown as, in both languages of the portal; a test keeps it equal to the resources.
    private static readonly string[] s_shownSystemNames =
    [
        "Chủ sở hữu", "Quản trị viên", "Trưởng nhóm chăm sóc khách hàng", "Kiểm soát viên", "Nhân viên chăm sóc khách hàng",
        "Thành viên", "Chỉ đọc", "Khách",
        "Owner", "Administrator", "Customer service supervisor", "Auditor", "Customer service agent", "Member", "Read only", "Guest",
    ];

    /// <summary>
    /// Whether <paramref name="name"/> reads like the shown name of a system role, in either language: case, outer spaces
    /// and the way the accents are encoded do not tell them apart.
    /// </summary>
    public static bool IsSystemName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return s_shownSystemNames.Contains(name.Trim().Normalize(NormalizationForm.FormC), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Returns the resource key of a system role, or null for a slug the portal does not know.</summary>
    public static string? SystemKey(string slug) => SystemSlugs.Contains(slug, StringComparer.Ordinal) ? "Role_System_" + slug : null;

    /// <summary>Returns the name of <paramref name="role"/>; <paramref name="text"/> resolves a resource key.</summary>
    public static string Of(OrganizationRoleDefinitionWire role, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(text);
        return role.IsSystem && SystemKey(role.Slug) is { } key ? text(key) : role.DisplayName;
    }

    /// <summary>
    /// Returns the name of the role with <paramref name="slug"/>. Without that role in <paramref name="roles"/> (the
    /// caller may not read them) a system slug still has its name, and any other slug is shown as it is.
    /// </summary>
    public static string Of(string slug, IReadOnlyList<OrganizationRoleDefinitionWire> roles, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(text);
        return roles.FirstOrDefault(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)) is { } role ? Of(role, text)
            : SystemKey(slug) is { } key ? text(key)
            : slug;
    }
}
