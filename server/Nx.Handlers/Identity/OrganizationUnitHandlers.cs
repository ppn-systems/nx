// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

        this._service = service;
        this._registry = registry;
    }

    /// <summary>Opcode <c>0x1040</c>. Lists the organization's units.</summary>
    [PacketOpcode(IdentityOpCode.ListOrganizationUnits)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public async ValueTask HandleListOrganizationUnitsAsync(IPacketContext<ListOrganizationUnits> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CancellationToken ct = context.CancellationToken;
        if (!this._registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await ReplyListAsync(context.Sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<OrganizationUnitRecord> units) = await this._service.ListUnitsAsync(rc, ct).ConfigureAwait(false);
        await ReplyListAsync(context.Sender, status, IdentityWireMapper.ToWireOrganizationUnits(units), ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1042</c>. Creates (empty unit id) or renames an organization unit.</summary>
    [PacketOpcode(IdentityOpCode.UpsertOrganizationUnit)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public async ValueTask HandleUpsertOrganizationUnitAsync(IPacketContext<UpsertOrganizationUnit> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CancellationToken ct = context.CancellationToken;
        Guid unitId = context.Packet.UnitId;
        OrganizationUnitKind kind = context.Packet.Kind;
        string name = context.Packet.Name;
        if (!this._registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await ReplyUpsertAsync(context.Sender, OpStatus.Unauthorized, Guid.Empty, Guid.Empty, ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, Guid resultUnitId, RoomId roomId) = await this._service
            .UpsertUnitAsync(rc, unitId, kind, name, ct)
            .ConfigureAwait(false);
        await ReplyUpsertAsync(context.Sender, status, resultUnitId, roomId.Value, ct).ConfigureAwait(false);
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
            this._registry,
            (this._service, unitId),
            static (rc, state, ct) => state._service.DeleteUnitAsync(rc, state.unitId, ct));
    }

    /// <summary>Opcode <c>0x1046</c>. Lists the members assigned to a unit.</summary>
    [PacketOpcode(IdentityOpCode.ListOrganizationUnitMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public async ValueTask HandleListOrganizationUnitMembersAsync(IPacketContext<ListOrganizationUnitMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CancellationToken ct = context.CancellationToken;
        Guid unitId = context.Packet.UnitId;
        if (!this._registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await ReplyMembersAsync(context.Sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<MemberId> memberIds) = await this._service.ListUnitMembersAsync(rc, unitId, ct).ConfigureAwait(false);
        await ReplyMembersAsync(context.Sender, status, IdentityWireMapper.ToWireMemberIds(memberIds), ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1048</c>. Replaces the assigned member set of a unit.</summary>
    [PacketOpcode(IdentityOpCode.SetOrganizationUnitMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(15_000)]
    [RequirePermission(Permissions.OrganizationUnitManage)]
    public async ValueTask HandleSetOrganizationUnitMembersAsync(IPacketContext<SetOrganizationUnitMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CancellationToken ct = context.CancellationToken;
        Guid unitId = context.Packet.UnitId;
        Guid[] wireIds = context.Packet.MemberIds;
        if (!this._registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await ReplySetAsync(context.Sender, OpStatus.Unauthorized, 0, 0, ct).ConfigureAwait(false);
            return;
        }

        MemberId[] memberIds = new MemberId[wireIds.Length];
        for (int i = 0; i < wireIds.Length; i++)
        {
            memberIds[i] = new MemberId(wireIds[i]);
        }

        (OpStatus status, int added, int removed) = await this._service.SetUnitMembersAsync(rc, unitId, memberIds, ct).ConfigureAwait(false);
        await ReplySetAsync(context.Sender, status, added, removed, ct).ConfigureAwait(false);
    }

    private static ValueTask ReplyListAsync(IPacketSender sender, OpStatus status, OrganizationUnitWire[] units, CancellationToken ct)
        => PacketReplies.ReplyAsync<ListOrganizationUnitsReply, (OpStatus Status, OrganizationUnitWire[] Units)>(
            sender,
            (status, units),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Units = state.Units;
            },
            ct);

    private static ValueTask ReplyUpsertAsync(IPacketSender sender, OpStatus status, Guid unitId, Guid roomId, CancellationToken ct)
        => PacketReplies.ReplyAsync<UpsertOrganizationUnitReply, (OpStatus Status, Guid UnitId, Guid RoomId)>(
            sender,
            (status, unitId, roomId),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.UnitId = state.UnitId;
                reply.RoomId = state.RoomId;
            },
            ct);

    private static ValueTask ReplyMembersAsync(IPacketSender sender, OpStatus status, Guid[] memberIds, CancellationToken ct)
        => PacketReplies.ReplyAsync<ListOrganizationUnitMembersReply, (OpStatus Status, Guid[] MemberIds)>(
            sender,
            (status, memberIds),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.MemberIds = state.MemberIds;
            },
            ct);

    private static ValueTask ReplySetAsync(IPacketSender sender, OpStatus status, int added, int removed, CancellationToken ct)
        => PacketReplies.ReplyAsync<SetOrganizationUnitMembersReply, (OpStatus Status, int Added, int Removed)>(
            sender,
            (status, added, removed),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Added = state.Added;
                reply.Removed = state.Removed;
            },
            ct);
}
