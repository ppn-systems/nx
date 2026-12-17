// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Deterministic, reflection-free permission evaluator combining <see cref="OrganizationRole"/> and <see cref="OrganizationCapabilities"/>.
/// </summary>
public static class RolePermissions
{
    /// <summary>
    /// Evaluates whether <paramref name="role"/> with <paramref name="capabilities"/> grants <paramref name="permission"/>.
    /// Admins and owners do not implicitly receive <see cref="NxPermissionKind.OverseeRead"/>; explicit
    /// <see cref="OrganizationCapabilities.Oversee"/> is always required.
    /// </summary>
    public static bool HasPermission(OrganizationRole role, OrganizationCapabilities capabilities, NxPermissionKind permission)
        => permission switch
        {
            NxPermissionKind.None => true,
            NxPermissionKind.SessionManageOwn => role is OrganizationRole.Guest or OrganizationRole.Member or OrganizationRole.Admin or OrganizationRole.Owner,
            NxPermissionKind.RoomPost => role is OrganizationRole.Guest or OrganizationRole.Member or OrganizationRole.Admin or OrganizationRole.Owner,
            NxPermissionKind.MemberInvite => role is OrganizationRole.Admin or OrganizationRole.Owner,
            NxPermissionKind.MemberManage => role is OrganizationRole.Admin or OrganizationRole.Owner,
            NxPermissionKind.SessionRevokeAny => role is OrganizationRole.Admin or OrganizationRole.Owner,
            NxPermissionKind.OverseeRead => role is not OrganizationRole.Guest && capabilities.HasFlag(OrganizationCapabilities.Oversee),
            NxPermissionKind.OmnichannelHandle => role is not OrganizationRole.Guest
                && (capabilities.HasFlag(OrganizationCapabilities.OmniAgent) || capabilities.HasFlag(OrganizationCapabilities.OmniSupervisor)),
            NxPermissionKind.OmnichannelSupervise => role is not OrganizationRole.Guest && capabilities.HasFlag(OrganizationCapabilities.OmniSupervisor),
            NxPermissionKind.ComplianceExport => role is not OrganizationRole.Guest && capabilities.HasFlag(OrganizationCapabilities.ComplianceExport),
            _ => false,
        };
}
