// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity.Organizations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Identity.Units.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles organization unit (class, campus, team) administration packets (<c>0x1040–0x1049</c>).
/// Every packet requires the explicit <c>organization.unit.manage</c> permission.
/// </summary>
[PacketHandler("Nx.Identity.OrganizationUnits")]
public sealed class OrganizationUnitHandlers
{
    private readonly IOrganizationUnitService _service;
    private readonly ConnectionRegistry _registry;

    internal OrganizationUnitHandlers(IOrganizationUnitService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1040</c>. Lists the organization's units.</summary>
    [PacketOpcode(IdentityOpCode.ListOrganizationUnits)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public ValueTask HandleListOrganizationUnitsAsync(IPacketContext<ListOrganizationUnits> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListOrganizationUnits, ListOrganizationUnitsReply, IOrganizationUnitService, (OpStatus Status, OrganizationUnitWire[] Units)>(
            context,
            _registry,
            _service,
            static async (rc, service, ct) =>
            {
                (OpStatus status, IReadOnlyList<OrganizationUnitRecord> units) = await service.ListUnitsAsync(rc, ct).ConfigureAwait(false);
                return (status, IdentityWireMapper.ToWireOrganizationUnits(units));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Units = res.Units;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Units = [];
            });
    }

    /// <summary>Opcode <c>0x1042</c>. Creates (empty unit id) or renames an organization unit.</summary>
    [PacketOpcode(IdentityOpCode.UpsertOrganizationUnit)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public ValueTask HandleUpsertOrganizationUnitAsync(IPacketContext<UpsertOrganizationUnit> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid unitId = context.Packet.UnitId;
        OrganizationUnitKind kind = context.Packet.Kind;
        string name = context.Packet.Name;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<UpsertOrganizationUnit, UpsertOrganizationUnitReply, (IOrganizationUnitService Service, Guid UnitId, OrganizationUnitKind Kind, string Name), (OpStatus Status, Guid UnitId, Guid RoomId)>(
            context,
            _registry,
            (_service, unitId, kind, name),
            static async (rc, state, ct) =>
            {
                (OpStatus status, Guid resultUnitId, RoomId roomId) = await state.Service
                    .UpsertUnitAsync(rc, state.UnitId, state.Kind, state.Name, ct)
                    .ConfigureAwait(false);
                return (status, resultUnitId, roomId.Value);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.UnitId = res.UnitId;
                reply.RoomId = res.RoomId;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.UnitId = Guid.Empty;
                reply.RoomId = Guid.Empty;
            });
    }

    /// <summary>Opcode <c>0x1044</c>. Deletes an organization unit and archives its managed room.</summary>
    [PacketOpcode(IdentityOpCode.DeleteOrganizationUnit)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public ValueTask HandleDeleteOrganizationUnitAsync(IPacketContext<DeleteOrganizationUnit> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid unitId = context.Packet.UnitId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, unitId),
            static (rc, state, ct) => state._service.DeleteUnitAsync(rc, state.unitId, ct));
    }

    /// <summary>Opcode <c>0x1046</c>. Lists the members assigned to a unit.</summary>
    [PacketOpcode(IdentityOpCode.ListOrganizationUnitMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public ValueTask HandleListOrganizationUnitMembersAsync(IPacketContext<ListOrganizationUnitMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid unitId = context.Packet.UnitId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListOrganizationUnitMembers, ListOrganizationUnitMembersReply, (IOrganizationUnitService Service, Guid UnitId), (OpStatus Status, Guid[] MemberIds)>(
            context,
            _registry,
            (_service, unitId),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<MemberId> memberIds) = await state.Service
                    .ListUnitMembersAsync(rc, state.UnitId, ct)
                    .ConfigureAwait(false);
                return (status, IdentityWireMapper.ToWireMemberIds(memberIds));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.MemberIds = res.MemberIds;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MemberIds = [];
            });
    }

    /// <summary>Opcode <c>0x1048</c>. Adds members to a unit and removes members from it.</summary>
    [PacketOpcode(IdentityOpCode.SetOrganizationUnitMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(15_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public ValueTask HandleSetOrganizationUnitMembersAsync(IPacketContext<SetOrganizationUnitMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid unitId = context.Packet.UnitId;
        Guid[] addIds = context.Packet.AddMemberIds;
        Guid[] removeIds = context.Packet.RemoveMemberIds;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SetOrganizationUnitMembers, SetOrganizationUnitMembersReply, (IOrganizationUnitService Service, Guid UnitId, Guid[] AddIds, Guid[] RemoveIds), (OpStatus Status, int Added, int Removed)>(
            context,
            _registry,
            (_service, unitId, addIds, removeIds),
            static async (rc, state, ct) =>
            {
                (OpStatus status, int added, int removed) = await state.Service
                    .ChangeUnitMembersAsync(rc, state.UnitId, ToMemberIds(state.AddIds), ToMemberIds(state.RemoveIds), ct)
                    .ConfigureAwait(false);
                return (status, added, removed);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Added = res.Added;
                reply.Removed = res.Removed;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Added = 0;
                reply.Removed = 0;
            });
    }

    private static MemberId[] ToMemberIds(Guid[] wireIds)
    {
        MemberId[] memberIds = new MemberId[wireIds.Length];
        for (int i = 0; i < memberIds.Length; i++)
        {
            memberIds[i] = new MemberId(wireIds[i]);
        }

        return memberIds;
    }
}
