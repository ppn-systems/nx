// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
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
    public async ValueTask HandleListOrganizationRolesAsync(IPacketContext<ListOrganizationRoles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendListRolesReplyAsync(sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<OrganizationRoleDefinition> roles = await _rbacService
            .ListRolesAsync(rc, ct)
            .ConfigureAwait(false);

        OrganizationRoleDefinitionWire[] wireRoles = IdentityWireMapper.ToWireRoles(roles);

        await SendListRolesReplyAsync(sender, OpStatus.Ok, wireRoles, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1012</c>. Creates or updates an organization RBAC role in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.UpsertOrganizationRole)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleManage)]
    public async ValueTask HandleUpsertOrganizationRoleAsync(IPacketContext<UpsertOrganizationRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        UpsertOrganizationRoleCommand command = BuildUpsertRoleCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendUpsertRoleReplyAsync(sender, OpStatus.Unauthorized, Guid.Empty, ct).ConfigureAwait(false);
            return;
        }

        UpsertOrganizationRoleOutcome outcome = await _rbacService
            .UpsertOrganizationRoleAsync(rc, command, ct)
            .ConfigureAwait(false);

        await SendUpsertRoleReplyAsync(
            sender,
            outcome.Status,
            outcome.RoleId.Value,
            ct).ConfigureAwait(false);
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
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_rbacService, slug),
            static (rc, state, ct) => state._rbacService.DeleteOrganizationRoleAsync(rc, state.slug, ct));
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

        if (!IdentityWireMapper.TryToRoleGrants(context.Packet.RoleGrants, out string[] roleSlugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc))
        {
            return PacketReplies.SendMutationAsync(context.Sender, OpStatus.Invalid, IdentityOpCode.SetMemberRoles, context.CancellationToken);
        }

        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_rbacService, targetMemberId, roleSlugs, expiresAtUtc),
            static (rc, state, ct) => state._rbacService.SetMemberRolesAsync(rc, state.targetMemberId, state.roleSlugs, state.expiresAtUtc, ct));
    }

    private static ValueTask SendListRolesReplyAsync(
        IPacketSender sender,
        OpStatus status,
        OrganizationRoleDefinitionWire[] roles,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListOrganizationRolesReply, (OpStatus Status, OrganizationRoleDefinitionWire[] Roles)>(
            sender,
            (status, roles),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Roles = state.Roles;
            },
            ct);

    private static ValueTask SendUpsertRoleReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roleId,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<UpsertOrganizationRoleReply, (OpStatus Status, Guid RoleId)>(
            sender,
            (status, roleId),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoleId = state.RoleId;
            },
            ct);

    private static UpsertOrganizationRoleCommand BuildUpsertRoleCommand(UpsertOrganizationRole packet)
        => new()
        {
            Slug = packet.Slug,
            DisplayName = packet.DisplayName,
            Priority = packet.RolePriority,
            Permissions = packet.Permissions,
            Inherits = packet.Inherits,
        };
}
