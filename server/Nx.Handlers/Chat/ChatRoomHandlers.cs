// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles room opening, channel creation, and room membership packets.</summary>
[PacketHandler("Nx.Chat.Rooms")]
public sealed class ChatRoomHandlers
{
    private readonly IRoomCreationService _creation;
    private readonly IRoomMembershipService _membership;
    private readonly ConnectionRegistry _registry;

    internal ChatRoomHandlers(IRoomCreationService creation, IRoomMembershipService membership, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(creation);
        ArgumentNullException.ThrowIfNull(membership);
        ArgumentNullException.ThrowIfNull(registry);
        _creation = creation;
        _membership = membership;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2000</c>. Opens or lazily creates a 1-1 direct message room.</summary>
    [PacketOpcode(ChatOpCode.OpenDirectRoom)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleOpenDirectRoomAsync(IPacketContext<OpenDirectRoom> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId peerMemberId = new(context.Packet.PeerMemberId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<OpenDirectRoom, OpenRoomReply, (IRoomCreationService Creation, MemberId PeerMemberId), OpenRoomResult>(
            context,
            _registry,
            (_creation, peerMemberId),
            static (rc, state, ct) => state.Creation.OpenDirectRoomAsync(rc, state.PeerMemberId, ct),
            FillOpenRoomReply,
            static (reply, _) => FillOpenRoomUnauthorized(reply));
    }

    /// <summary>Opcode <c>0x2002</c>. Creates a public or private channel.</summary>
    [PacketOpcode(ChatOpCode.CreateChannel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleCreateChannelAsync(IPacketContext<CreateChannel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CreateChannelCommand command = ChatWireMapper.ToCreateChannelCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<CreateChannel, OpenRoomReply, (IRoomCreationService Creation, CreateChannelCommand Command), OpenRoomResult>(
            context,
            _registry,
            (_creation, command),
            static (rc, state, ct) => state.Creation.CreateChannelAsync(rc, state.Command, ct),
            FillOpenRoomReply,
            static (reply, _) => FillOpenRoomUnauthorized(reply));
    }

    /// <summary>Opcode <c>0x2004</c>. Joins a public channel in the caller's organization.</summary>
    [PacketOpcode(ChatOpCode.JoinPublicChannel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatChannelJoinPublic)]
    public ValueTask HandleJoinPublicChannelAsync(IPacketContext<JoinPublicChannel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_membership, roomId),
            static (rc, state, ct) => state._membership.JoinPublicChannelAsync(rc, state.roomId, ct));
    }

    /// <summary>Opcode <c>0x20AC</c>. Lists the public channels of the caller's organization that can be joined.</summary>
    [PacketOpcode(ChatOpCode.ListPublicChannels)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatChannelJoinPublic)]
    public ValueTask HandleListPublicChannelsAsync(IPacketContext<ListPublicChannels> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ListPublicChannels packet = context.Packet;
        string query = packet.Query;
        RoomId afterRoomId = new(packet.AfterRoomId);
        int limit = packet.Limit;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListPublicChannels, ListPublicChannelsReply, (IRoomMembershipService Membership, string Query, RoomId AfterRoomId, int Limit), (OpStatus Status, IReadOnlyList<PublicChannelRecord> Channels, bool HasMore)>(
            context,
            _registry,
            (_membership, query, afterRoomId, limit),
            static (rc, state, ct) => state.Membership.ListPublicChannelsAsync(rc, state.Query, state.AfterRoomId, state.Limit, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.Channels = ChatWireMapper.ToWirePublicChannels(result.Channels);
                reply.HasMore = result.HasMore;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Channels = [];
                reply.HasMore = false;
            });
    }

    /// <summary>Opcode <c>0x2006</c>. Adds organization members to a channel.</summary>
    [PacketOpcode(ChatOpCode.AddRoomMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatRoomManageMembers)]
    public ValueTask HandleAddRoomMembersAsync(IPacketContext<AddRoomMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        IReadOnlyList<MemberId> memberIds = ChatWireMapper.ToMemberIdList(context.Packet.MemberIds);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_membership, roomId, memberIds),
            static (rc, state, ct) => state._membership.AddRoomMembersAsync(rc, state.roomId, state.memberIds, ct));
    }

    /// <summary>Opcode <c>0x2008</c>. Leaves a non-managed channel.</summary>
    [PacketOpcode(ChatOpCode.LeaveRoom)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleLeaveRoomAsync(IPacketContext<LeaveRoom> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_membership, roomId),
            static (rc, state, ct) => state._membership.LeaveRoomAsync(rc, state.roomId, ct));
    }

    private static void FillOpenRoomReply(OpenRoomReply reply, OpenRoomResult result)
    {
        reply.Status = result.Status;
        reply.RoomId = result.RoomId.Value;
        reply.Kind = result.Kind;
        reply.LastSeq = result.LastSeq;
    }

    private static void FillOpenRoomUnauthorized(OpenRoomReply reply)
    {
        reply.Status = OpStatus.Unauthorized;
        reply.RoomId = Guid.Empty;
        reply.Kind = RoomKind.Direct;
        reply.LastSeq = 0;
    }
}
