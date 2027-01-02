// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Administration.C2S;
using Nx.Contracts.Chat.Administration.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>
/// Channel administration. Every packet needs <c>chat.room.administer</c>, checked here and again by the service; no
/// reply carries anything said in a room.
/// </summary>
[PacketHandler("Nx.Chat.RoomAdministration")]
public sealed class ChatRoomAdministrationHandlers
{
    private readonly IRoomAdministrationService _administration;
    private readonly ConnectionRegistry _registry;

    internal ChatRoomAdministrationHandlers(IRoomAdministrationService administration, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(administration);
        ArgumentNullException.ThrowIfNull(registry);
        _administration = administration;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x20A0</c>.</summary>
    [PacketOpcode(ChatOpCode.ListAdministeredRooms)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10000)]
    [RequirePermission(Permissions.ChatRoomAdminister)]
    public ValueTask HandleListAdministeredRoomsAsync(IPacketContext<ListAdministeredRooms> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string query = context.Packet.Query;
        AdministeredRoomKindFilter kind = context.Packet.Kind;
        AdministeredRoomFilter filter = context.Packet.Filter;
        RoomId afterRoomId = new(context.Packet.AfterRoomId);
        int limit = context.Packet.Limit;
        int page = context.Packet.Page;
        AdministeredRoomSort sort = context.Packet.Sort;
        bool descending = context.Packet.Descending;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListAdministeredRooms, ListAdministeredRoomsReply, (IRoomAdministrationService Administration, string Query, AdministeredRoomKindFilter Kind, AdministeredRoomFilter Filter, RoomId AfterRoomId, int Limit, int Page, AdministeredRoomSort Sort, bool Descending), (OpStatus Status, IReadOnlyList<AdministeredRoomRecord> Rooms, bool HasMore, PageTotal Total)>(
            context,
            _registry,
            (_administration, query, kind, filter, afterRoomId, limit, page, sort, descending),
            static (rc, state, ct) => state.Administration.ListRoomsAsync(rc, state.Query, state.Kind, state.Filter, state.AfterRoomId, state.Limit, state.Page, state.Sort, state.Descending, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Rooms = ChatWireMapper.ToWireAdministeredRooms(res.Rooms);
                reply.HasMore = res.HasMore;
                reply.Total = res.Total.Total;
                reply.TotalIsMore = res.Total.IsMore;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Rooms = [];
                reply.HasMore = false;
                reply.Total = 0;
                reply.TotalIsMore = false;
            });
    }

    /// <summary>Opcode <c>0x20A2</c>.</summary>
    [PacketOpcode(ChatOpCode.ListAdministeredRoomMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10000)]
    [RequirePermission(Permissions.ChatRoomAdminister)]
    public ValueTask HandleListAdministeredRoomMembersAsync(IPacketContext<ListAdministeredRoomMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        string query = context.Packet.Query;
        MemberId afterMemberId = new(context.Packet.AfterMemberId);
        RoomMemberRole afterRole = context.Packet.AfterRole;
        int limit = context.Packet.Limit;
        int page = context.Packet.Page;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListAdministeredRoomMembers, ListAdministeredRoomMembersReply, (IRoomAdministrationService Administration, RoomId RoomId, string Query, MemberId AfterMemberId, RoomMemberRole AfterRole, int Limit, int Page), (OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members, bool HasMore, PageTotal Total)>(
            context,
            _registry,
            (_administration, roomId, query, afterMemberId, afterRole, limit, page),
            static (rc, state, ct) => state.Administration
                .ListMembersAsync(rc, state.RoomId, state.Query, state.AfterMemberId, state.AfterRole, state.Limit, state.Page, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Members = ChatWireMapper.ToWireRoomMembers(res.Members);
                reply.HasMore = res.HasMore;
                reply.Total = res.Total.Total;
                reply.TotalIsMore = res.Total.IsMore;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Members = [];
                reply.HasMore = false;
                reply.Total = 0;
                reply.TotalIsMore = false;
            });
    }

    /// <summary>Opcode <c>0x20A4</c>.</summary>
    [PacketOpcode(ChatOpCode.SetAdministeredRoomRole)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5000)]
    [RequirePermission(Permissions.ChatRoomAdminister)]
    public ValueTask HandleSetAdministeredRoomRoleAsync(IPacketContext<SetAdministeredRoomRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MemberId memberId = new(context.Packet.MemberId);
        RoomMemberRole role = context.Packet.Role;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_administration, roomId, memberId, role),
            static (rc, state, ct) => state._administration.SetRoleAsync(rc, state.roomId, state.memberId, state.role, ct));
    }

    /// <summary>Opcode <c>0x20A6</c>.</summary>
    [PacketOpcode(ChatOpCode.AddAdministeredRoomMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(10000)]
    [RequirePermission(Permissions.ChatRoomAdminister)]
    public ValueTask HandleAddAdministeredRoomMembersAsync(IPacketContext<AddAdministeredRoomMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        IReadOnlyList<MemberId> memberIds = ChatWireMapper.ToMemberIdList(context.Packet.MemberIds);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_administration, roomId, memberIds),
            static (rc, state, ct) => state._administration.AddMembersAsync(rc, state.roomId, state.memberIds, ct));
    }

    /// <summary>Opcode <c>0x20A8</c>.</summary>
    [PacketOpcode(ChatOpCode.RemoveAdministeredRoomMember)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5000)]
    [RequirePermission(Permissions.ChatRoomAdminister)]
    public ValueTask HandleRemoveAdministeredRoomMemberAsync(IPacketContext<RemoveAdministeredRoomMember> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MemberId memberId = new(context.Packet.MemberId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_administration, roomId, memberId),
            static (rc, state, ct) => state._administration.RemoveMemberAsync(rc, state.roomId, state.memberId, ct));
    }

    /// <summary>Opcode <c>0x20AA</c>.</summary>
    [PacketOpcode(ChatOpCode.SetRoomClosed)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5000)]
    [RequirePermission(Permissions.ChatRoomAdminister)]
    public ValueTask HandleSetRoomClosedAsync(IPacketContext<SetRoomClosed> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        bool isClosed = context.Packet.IsClosed;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_administration, roomId, isClosed),
            static (rc, state, ct) => state._administration.SetClosedAsync(rc, state.roomId, state.isClosed, ct));
    }
}
