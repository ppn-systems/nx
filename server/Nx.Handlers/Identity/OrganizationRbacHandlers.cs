// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles organization RBAC role listing, custom role management, and member role assignment packets (<c>0x1010–0x1016</c>).
/// </summary>
[PacketHandler("Nx.Identity.Rbac")]
public sealed class OrganizationRbacHandlers
{
    private readonly IOrganizationRbacService _rbacService;
    private readonly ConnectionRegistry _registry;

    internal OrganizationRbacHandlers(IOrganizationRbacService rbacService, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(rbacService);
        ArgumentNullException.ThrowIfNull(registry);

        _rbacService = rbacService;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1010</c>. Lists all system and custom RBAC roles in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.ListOrganizationRoles)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleRead)]
    public ValueTask HandleListOrganizationRolesAsync(IPacketContext<ListOrganizationRoles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListOrganizationRoles, ListOrganizationRolesReply, IOrganizationRbacService, (OpStatus Status, OrganizationRoleDefinitionWire[] Roles)>(
            context,
            this._registry,
            this._rbacService,
            static async (rc, service, ct) =>
            {
                IReadOnlyList<OrganizationRoleDefinition> roles = await service.ListRolesAsync(rc, ct).ConfigureAwait(false);
                return (OpStatus.Ok, IdentityWireMapper.ToWireRoles(roles));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Roles = res.Roles;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Roles = [];
            });
    }

    /// <summary>Opcode <c>0x1012</c>. Creates or updates an organization RBAC role in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.UpsertOrganizationRole)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleManage)]
    public ValueTask HandleUpsertOrganizationRoleAsync(IPacketContext<UpsertOrganizationRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        UpsertOrganizationRoleCommand command = BuildUpsertRoleCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<UpsertOrganizationRole, UpsertOrganizationRoleReply, (IOrganizationRbacService Service, UpsertOrganizationRoleCommand Command), (OpStatus Status, Guid RoleId)>(
            context,
            this._registry,
            (this._rbacService, command),
            static async (rc, state, ct) =>
            {
                UpsertOrganizationRoleOutcome outcome = await state.Service
                    .UpsertOrganizationRoleAsync(rc, state.Command, ct)
                    .ConfigureAwait(false);
                return (outcome.Status, outcome.RoleId.Value);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RoleId = res.RoleId;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RoleId = Guid.Empty;
            });
    }

    /// <summary>Opcode <c>0x1014</c>. Deletes a custom (non-system) RBAC role in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.DeleteOrganizationRole)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleManage)]
    public ValueTask HandleDeleteOrganizationRoleAsync(IPacketContext<DeleteOrganizationRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string slug = context.Packet.Slug;
        long revision = context.Packet.BaseRevision;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_rbacService, slug, revision),
            static (rc, state, ct) => state._rbacService.DeleteOrganizationRoleAsync(rc, state.slug, state.revision, ct));
    }

    /// <summary>Opcode <c>0x1016</c>. Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.SetMemberRoles)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleAssign)]
    public ValueTask HandleSetMemberRolesAsync(IPacketContext<SetMemberRoles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId targetMemberId = new(context.Packet.TargetMemberId);

        if (!IdentityWireMapper.TryToRoleGrants(context.Packet.RoleGrants, out string[] roleSlugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc)
            || !IdentityWireMapper.TryToMemberRoleGrants(context.Packet.BaseGrants, out IReadOnlyList<MemberRoleGrant> basedOn))
        {
            return PacketReplies.SendMutationAsync(context.Sender, OpStatus.Invalid, IdentityOpCode.SetMemberRoles, context.CancellationToken);
        }

        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_rbacService, targetMemberId, roleSlugs, expiresAtUtc, basedOn),
            static (rc, state, ct) => state._rbacService.SetMemberRolesAsync(rc, state.targetMemberId, state.roleSlugs, state.expiresAtUtc, state.basedOn, ct));
    }

    private static UpsertOrganizationRoleCommand BuildUpsertRoleCommand(UpsertOrganizationRole packet)
        => new()
        {
            Slug = packet.Slug,
            DisplayName = packet.DisplayName,
            Priority = packet.RolePriority,
            Permissions = packet.Permissions,
            Inherits = packet.Inherits,
            BaseRevision = packet.BaseRevision,
        };
}
