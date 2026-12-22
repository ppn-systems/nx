// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;

namespace Nx.Socket.Abstractions;

/// <summary>Organization roles, role grants and permission pushes.</summary>
public interface IRoleSocketClient
{
    /// <summary>Lists all system and custom RBAC roles in the caller's organization.</summary>
    Task<(OpStatus Status, OrganizationRoleDefinitionWire[] Roles)> ListOrganizationRolesAsync(
        CancellationToken ct = default);

    /// <summary>Creates or updates an organization RBAC role inside the caller's organization.</summary>
    Task<(OpStatus Status, Guid RoleId)> UpsertOrganizationRoleAsync(
        string slug,
        string displayName,
        short rolePriority,
        string[] permissions,
        string[]? inheritedRoleSlugs = null,
        CancellationToken ct = default);

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    Task<OpStatus> DeleteOrganizationRoleAsync(string slug, CancellationToken ct = default);

    /// <summary>Subscribes to server pushes that replace the caller's effective permission nodes.</summary>
    IDisposable SubscribeMemberPermissionsChanged(Action<string[]> callback);

    /// <summary>Subscribes to the server-computed organization Admin/Owner flag carried by permission pushes.</summary>
    IDisposable SubscribeOrganizationAdminChanged(Action<bool> callback);

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization (<c>ExpiresAtUnixMs</c> 0 = permanent).</summary>
    Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        RoleGrantWire[] roleGrants,
        CancellationToken ct = default);
}
