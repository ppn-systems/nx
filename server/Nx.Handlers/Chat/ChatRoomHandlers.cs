// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.C2S;
using Nx.Contracts.Chat.S2C;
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
    public async ValueTask HandleOpenDirectRoomAsync(IPacketContext<OpenDirectRoom> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        MemberId peerMemberId = new(context.Packet.PeerMemberId);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendOpenRoomErrorAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        OpenRoomResult result = await _creation.OpenDirectRoomAsync(rc, peerMemberId, ct).ConfigureAwait(false);
        await SendOpenRoomResultAsync(sender, result, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2002</c>. Creates a public or private channel.</summary>
    [PacketOpcode(ChatOpCode.CreateChannel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleCreateChannelAsync(IPacketContext<CreateChannel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        CreateChannelCommand command = ChatWireMapper.ToCreateChannelCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendOpenRoomErrorAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        OpenRoomResult result = await _creation.CreateChannelAsync(rc, command, ct).ConfigureAwait(false);
        await SendOpenRoomResultAsync(sender, result, ct).ConfigureAwait(false);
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

    private static ValueTask SendOpenRoomErrorAsync(IPacketSender sender, OpStatus status, CancellationToken ct)
    {
        return PacketReplies.ReplyAsync<OpenRoomReply, OpStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.RoomId = Guid.Empty;
                reply.Kind = RoomKind.Direct;
                reply.LastSeq = 0;
            },
            ct);
    }

    private static ValueTask SendOpenRoomResultAsync(IPacketSender sender, OpenRoomResult result, CancellationToken ct)
        => PacketReplies.ReplyAsync<OpenRoomReply, OpenRoomResult>(
            sender,
            result,
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RoomId = res.RoomId.Value;
                reply.Kind = res.Kind;
                reply.LastSeq = res.LastSeq;
            },
            ct);
}
