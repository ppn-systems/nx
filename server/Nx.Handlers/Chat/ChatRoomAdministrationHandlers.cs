// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Administration.C2S;
using Nx.Contracts.Chat.Administration.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;
using Nx.Handlers.Security;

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
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListAdministeredRooms, ListAdministeredRoomsReply, (IRoomAdministrationService Administration, string Query, AdministeredRoomKindFilter Kind, AdministeredRoomFilter Filter, RoomId AfterRoomId, int Limit), (OpStatus Status, IReadOnlyList<AdministeredRoomRecord> Rooms, bool HasMore)>(
            context,
            _registry,
            (_administration, query, kind, filter, afterRoomId, limit),
            static (rc, state, ct) => state.Administration.ListRoomsAsync(rc, state.Query, state.Kind, state.Filter, state.AfterRoomId, state.Limit, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Rooms = ChatWireMapper.ToWireAdministeredRooms(res.Rooms);
                reply.HasMore = res.HasMore;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Rooms = [];
                reply.HasMore = false;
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

        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        string query = context.Packet.Query;
        MemberId afterMemberId = new(context.Packet.AfterMemberId);
        RoomMemberRole afterRole = context.Packet.AfterRole;
        int limit = context.Packet.Limit;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListAdministeredRoomMembers, ListAdministeredRoomMembersReply, (IRoomAdministrationService Administration, RoomId RoomId, Guid RoomGuid, string Query, MemberId AfterMemberId, RoomMemberRole AfterRole, int Limit), (OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members, bool HasMore, Guid RoomGuid)>(
            context,
            _registry,
            (_administration, roomId, roomGuid, query, afterMemberId, afterRole, limit),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> members, bool hasMore) = await state.Administration
                    .ListMembersAsync(rc, state.RoomId, state.Query, state.AfterMemberId, state.AfterRole, state.Limit, ct)
                    .ConfigureAwait(false);
                return (status, members, hasMore, state.RoomGuid);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RoomId = res.RoomGuid;
                reply.Members = ChatWireMapper.ToWireRoomMembers(res.Members);
                reply.HasMore = res.HasMore;
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RoomId = state.RoomGuid;
                reply.Members = [];
                reply.HasMore = false;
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
        MemberId[] memberIds = [.. context.Packet.MemberIds.Select(static id => new MemberId(id))];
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
