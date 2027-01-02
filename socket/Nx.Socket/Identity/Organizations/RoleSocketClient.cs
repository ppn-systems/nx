// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Socket.Identity.Organizations;

/// <summary>Organization roles, role grants and permission pushes.</summary>
internal sealed class RoleSocketClient : IRoleSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public RoleSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Lists all system and custom RBAC roles in the caller's organization.</summary>
    public Task<(OpStatus Status, OrganizationRoleDefinitionWire[] Roles)> ListOrganizationRolesAsync(
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListOrganizationRoles, ListOrganizationRolesReply, (OpStatus, OrganizationRoleDefinitionWire[])>(
            static _ => { },
            static reply => (reply.Status, reply.Roles is null
                ? []
                : [.. reply.Roles.Select(static src => new OrganizationRoleDefinitionWire
                {
                    RoleId = src.RoleId,
                    Slug = src.Slug,
                    DisplayName = src.DisplayName,
                    Priority = src.Priority,
                    IsSystem = src.IsSystem,
                    Permissions = src.Permissions is null ? [] : [.. src.Permissions],
                    Inherits = src.Inherits is null ? [] : [.. src.Inherits],
                    Revision = src.Revision,
                })]),
            ct,
            RequestRetryMode.None);

    /// <summary>Creates or updates an organization RBAC role inside the caller's organization.</summary>
    public Task<(OpStatus Status, Guid RoleId)> UpsertOrganizationRoleAsync(
        string slug,
        string displayName,
        short rolePriority,
        string[] permissions,
        string[]? inheritedRoleSlugs = null,
        long baseRevision = 0,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<UpsertOrganizationRole, UpsertOrganizationRoleReply, (OpStatus, Guid)>(
            packet =>
            {
                packet.Slug = slug ?? string.Empty;
                packet.DisplayName = displayName ?? string.Empty;
                packet.RolePriority = rolePriority;
                packet.Permissions = permissions ?? [];
                packet.Inherits = inheritedRoleSlugs ?? [];
                packet.BaseRevision = baseRevision;
            },
            static reply => (reply.Status, reply.RoleId),
            ct,
            RequestRetryMode.None);

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    public Task<OpStatus> DeleteOrganizationRoleAsync(string slug, long baseRevision, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteOrganizationRole>(
            packet => PopulateDeleteOrganizationRole(packet, slug, baseRevision),
            ct);

    internal static void PopulateDeleteOrganizationRole(DeleteOrganizationRole packet, string? slug, long baseRevision)
    {
        packet.Slug = slug ?? string.Empty;
        packet.BaseRevision = baseRevision;
    }

    /// <summary>Subscribes to server pushes that replace the caller's effective permission nodes.</summary>
    public IDisposable SubscribeMemberPermissionsChanged(Action<string[]> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<MemberPermissionsChangedEvent>(
            pkt => callback(pkt.EffectivePermissions is null ? [] : [.. pkt.EffectivePermissions]));
    }

    /// <summary>Subscribes to the server-computed organization Admin/Owner flag carried by permission pushes.</summary>
    public IDisposable SubscribeOrganizationAdminChanged(Action<bool> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<MemberPermissionsChangedEvent>(pkt => callback(pkt.IsOrganizationAdmin));
    }

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    public Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        RoleGrantWire[] roleGrants,
        RoleGrantWire[] basedOn,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<SetMemberRoles>(
            packet => PopulateSetMemberRoles(packet, targetMemberId, roleGrants, basedOn),
            ct);

    internal static void PopulateSetMemberRoles(SetMemberRoles packet, Guid targetMemberId, RoleGrantWire[]? roleGrants, RoleGrantWire[]? basedOn)
    {
        packet.TargetMemberId = targetMemberId;
        packet.RoleGrants = roleGrants ?? [];
        packet.BaseGrants = basedOn ?? [];
    }
}
