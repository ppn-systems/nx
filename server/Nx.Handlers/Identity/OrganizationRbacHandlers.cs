// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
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

        OrganizationRoleDefinitionWire[] wireRoles = ToWireRoles(roles);

        await SendListRolesReplyAsync(sender, OpStatus.Ok, wireRoles, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1012</c>. Creates or updates a custom RBAC role in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.UpsertCustomRole)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleManage)]
    public async ValueTask HandleUpsertCustomRoleAsync(IPacketContext<UpsertCustomRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        UpsertCustomRoleCommand command = BuildUpsertRoleCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendUpsertRoleReplyAsync(sender, OpStatus.Unauthorized, Guid.Empty, ct).ConfigureAwait(false);
            return;
        }

        UpsertCustomRoleOutcome outcome = await _rbacService
            .UpsertCustomRoleAsync(rc, command, ct)
            .ConfigureAwait(false);

        await SendUpsertRoleReplyAsync(
            sender,
            IdentityWireMapper.MapRbacStatus(outcome.Status),
            outcome.RoleId.Value,
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1014</c>. Deletes a custom (non-system) RBAC role in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.DeleteCustomRole)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleManage)]
    public async ValueTask HandleDeleteCustomRoleAsync(IPacketContext<DeleteCustomRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        string slug = context.Packet.Slug;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, IdentityOpCode.DeleteCustomRole, ct)
                .ConfigureAwait(false);
            return;
        }

        RbacOperationStatus status = await _rbacService
            .DeleteCustomRoleAsync(rc, slug, ct)
            .ConfigureAwait(false);

        await PacketReplies.SendMutationAsync(
            sender,
            IdentityWireMapper.MapRbacStatus(status),
            IdentityOpCode.DeleteCustomRole,
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1016</c>. Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.SetMemberRoles)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleAssign)]
    public async ValueTask HandleSetMemberRolesAsync(IPacketContext<SetMemberRoles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        string[] roleSlugs = context.Packet.RoleSlugs;

        if (!IdentityWireMapper.TryParseRoleExpiries(context.Packet.RoleExpiresAtUnixMs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Invalid, IdentityOpCode.SetMemberRoles, ct)
                .ConfigureAwait(false);
            return;
        }

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, IdentityOpCode.SetMemberRoles, ct)
                .ConfigureAwait(false);
            return;
        }

        RbacOperationStatus status = await _rbacService
            .SetMemberRolesAsync(rc, targetMemberId, roleSlugs, expiresAtUtc, ct)
            .ConfigureAwait(false);

        await PacketReplies.SendMutationAsync(
            sender,
            IdentityWireMapper.MapRbacStatus(status),
            IdentityOpCode.SetMemberRoles,
            ct).ConfigureAwait(false);
    }

    private static ValueTask SendListRolesReplyAsync(
        IPacketSender sender,
        OpStatus status,
        OrganizationRoleDefinitionWire[] roles,
        CancellationToken ct)
    {
        PacketScope<ListOrganizationRolesReply> lease = PacketFactory<ListOrganizationRolesReply>.Acquire();
        try
        {
            ListOrganizationRolesReply reply = lease.Value;
            reply.Status = status;
            reply.Roles = roles;
            return sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static ValueTask SendUpsertRoleReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roleId,
        CancellationToken ct)
    {
        PacketScope<UpsertCustomRoleReply> lease = PacketFactory<UpsertCustomRoleReply>.Acquire();
        try
        {
            UpsertCustomRoleReply reply = lease.Value;
            reply.Status = status;
            reply.RoleId = roleId;
            return sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static UpsertCustomRoleCommand BuildUpsertRoleCommand(UpsertCustomRole packet)
        => new()
        {
            Slug = packet.Slug,
            DisplayName = packet.DisplayName,
            Priority = packet.RolePriority,
            Permissions = packet.Permissions,
            Inherits = packet.Inherits,
        };

    private static OrganizationRoleDefinitionWire[] ToWireRoles(IReadOnlyList<OrganizationRoleDefinition> roles)
    {
        OrganizationRoleDefinitionWire[] wireRoles = new OrganizationRoleDefinitionWire[roles.Count];
        for (int i = 0; i < roles.Count; i++)
        {
            OrganizationRoleDefinition role = roles[i];
            wireRoles[i] = new OrganizationRoleDefinitionWire
            {
                RoleId = role.Id.Value,
                Slug = role.Slug,
                DisplayName = role.DisplayName,
                Priority = role.Priority,
                AuthorityTier = (byte)role.AuthorityTier,
                IsSystem = role.IsSystem,
                Permissions = [.. role.Permissions],
                Inherits = [.. role.Inherits],
            };
        }

        return wireRoles;
    }
}
