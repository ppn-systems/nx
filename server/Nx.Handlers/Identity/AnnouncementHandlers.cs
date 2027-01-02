// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Announcements.C2S;
using Nx.Contracts.Identity.Announcements.S2C;
using Nx.Domain.Identity;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles announcement packets (<c>0x1060–0x106F</c>). Every signed-in member reads and closes the active ones; writing
/// them needs <c>organization.announcement.manage</c>.
/// </summary>
[PacketHandler("Nx.Identity.Announcements")]
public sealed class AnnouncementHandlers
{
    private readonly IAnnouncementService _service;
    private readonly ConnectionRegistry _registry;

    internal AnnouncementHandlers(IAnnouncementService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1060</c>. Lists the active announcements for the calling member.</summary>
    [PacketOpcode(IdentityOpCode.ListMyAnnouncements)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleListMyAnnouncementsAsync(IPacketContext<ListMyAnnouncements> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListMyAnnouncements, ListMyAnnouncementsReply, IAnnouncementService, (OpStatus Status, IReadOnlyList<MemberAnnouncement> Rows)>(
            context,
            _registry,
            _service,
            static (rc, service, ct) => service.ListMineAsync(rc, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Announcements = AnnouncementWireMapper.ToWire(res.Rows);
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Announcements = [];
            });
    }

    /// <summary>Opcode <c>0x1062</c>. Closes or confirms an announcement for the calling member.</summary>
    [PacketOpcode(IdentityOpCode.DismissAnnouncement)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleDismissAnnouncementAsync(IPacketContext<DismissAnnouncement> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid id = context.Packet.AnnouncementId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, id),
            static (rc, state, ct) => state._service.DismissAsync(rc, state.id, ct));
    }

    /// <summary>Opcode <c>0x1064</c>. Lists every announcement for its administrator.</summary>
    [PacketOpcode(IdentityOpCode.ListAnnouncements)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: OrganizationScopeMiddleware would answer with MutationResult; the service enforces
    // organization.announcement.manage and the reply carries Status = Forbidden.
    [PermissionCheckedByService(Permissions.OrganizationAnnouncementManage)]
    public ValueTask HandleListAnnouncementsAsync(IPacketContext<ListAnnouncements> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        long beforeEndsAt = context.Packet.BeforeEndsAtUnixMs;
        Guid beforeId = context.Packet.BeforeAnnouncementId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListAnnouncements, ListAnnouncementsReply, (IAnnouncementService Service, long BeforeEndsAt, Guid BeforeId), (OpStatus Status, ManagedAnnouncementPage? Page)>(
            context,
            _registry,
            (_service, beforeEndsAt, beforeId),
            static (rc, state, ct) => state.Service.ListAsync(rc, state.BeforeEndsAt, state.BeforeId, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Announcements = res.Page is null ? [] : AnnouncementWireMapper.ToWire(res.Page);
                reply.HasMore = res.Page?.HasMore ?? false;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Announcements = [];
                reply.HasMore = false;
            });
    }

    /// <summary>Opcode <c>0x1066</c>. Creates an announcement.</summary>
    [PacketOpcode(IdentityOpCode.CreateAnnouncement)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OrganizationAnnouncementManage)]
    public ValueTask HandleCreateAnnouncementAsync(IPacketContext<CreateAnnouncement> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CreateAnnouncement packet = context.Packet;
        AnnouncementInput input = new(packet.Title, packet.Body, packet.Level, packet.StartsAtUnixMs, packet.EndsAtUnixMs);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, input),
            static (rc, state, ct) => state._service.CreateAsync(rc, state.input, ct));
    }

    /// <summary>Opcode <c>0x1068</c>. Corrects a planned announcement.</summary>
    [PacketOpcode(IdentityOpCode.UpdateAnnouncement)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OrganizationAnnouncementManage)]
    public ValueTask HandleUpdateAnnouncementAsync(IPacketContext<UpdateAnnouncement> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        UpdateAnnouncement packet = context.Packet;
        Guid id = packet.AnnouncementId;
        AnnouncementInput input = new(packet.Title, packet.Body, packet.Level, packet.StartsAtUnixMs, packet.EndsAtUnixMs);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, id, input, packet.SeenUpdatedAtUnixMs),
            static (rc, state, ct) => state._service.UpdateAsync(rc, state.id, state.input, state.SeenUpdatedAtUnixMs, ct));
    }

    /// <summary>Opcode <c>0x106A</c>. Ends an active announcement.</summary>
    [PacketOpcode(IdentityOpCode.EndAnnouncement)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OrganizationAnnouncementManage)]
    public ValueTask HandleEndAnnouncementAsync(IPacketContext<EndAnnouncement> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid id = context.Packet.AnnouncementId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, id),
            static (rc, state, ct) => state._service.EndAsync(rc, state.id, ct));
    }

    /// <summary>Opcode <c>0x106C</c>. Withdraws a planned or active announcement.</summary>
    [PacketOpcode(IdentityOpCode.WithdrawAnnouncement)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OrganizationAnnouncementManage)]
    public ValueTask HandleWithdrawAnnouncementAsync(IPacketContext<WithdrawAnnouncement> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid id = context.Packet.AnnouncementId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, id),
            static (rc, state, ct) => state._service.WithdrawAsync(rc, state.id, ct));
    }
}
