// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Messages;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>
/// Handles internal chat room, messaging, read-cursor, and sync packets (<c>0x2000–0x2FFF</c>).
/// </summary>
[PacketHandler("Nx.Chat")]
public sealed class ChatHandlers
{
    private readonly IRoomMessagingService _messaging;
    private readonly IRoomSyncService _sync;
    private readonly ConnectionRegistry _registry;

    internal ChatHandlers(
        IRoomMessagingService messaging,
        IRoomSyncService sync,
        ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(messaging);
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(registry);
        _messaging = messaging;
        _sync = sync;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2010</c>. Sends a message (or inline quote-reply) idempotently.</summary>
    [PacketOpcode(ChatOpCode.SendMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatMessagePost)]
    public ValueTask HandleSendMessageAsync(IPacketContext<SendMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SendMessageCommand command = ChatWireMapper.ToSendMessageCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SendMessage, SendMessageReply, (IRoomMessagingService Messaging, SendMessageCommand Command), SendMessageResult>(
            context,
            _registry,
            (_messaging, command),
            static (rc, state, ct) => state.Messaging.SendMessageAsync(rc, state.Command, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.MessageId = result.MessageId.Value;
                reply.RoomSeq = result.RoomSeq;
                reply.CreatedAtUnixMs = result.Status == OpStatus.Ok ? result.CreatedAtUtc.ToUnixTimeMilliseconds() : 0L;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MessageId = Guid.Empty;
                reply.RoomSeq = 0;
                reply.CreatedAtUnixMs = 0;
            });
    }

    /// <summary>Opcode <c>0x2012</c>. Advances the caller's monotonic read cursor in a room.</summary>
    [PacketOpcode(ChatOpCode.MarkRoomRead)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleMarkRoomReadAsync(IPacketContext<MarkRoomRead> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        long upToSeq = context.Packet.UpToRoomSeq;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_messaging, roomId, upToSeq),
            static (rc, state, ct) => state._messaging.MarkRoomReadAsync(rc, state.roomId, state.upToSeq, ct));
    }

    /// <summary>Opcode <c>0x2020</c>. Synchronizes the caller's authoritative room list and unread state.</summary>
    [PacketOpcode(ChatOpCode.SyncRooms)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSyncRoomsAsync(IPacketContext<SyncRooms> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<SyncRooms, SyncRoomsReply, IRoomSyncService, SyncRoomsResult>(
            context,
            _registry,
            _sync,
            static (rc, sync, ct) => sync.SyncRoomsAsync(rc, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.Rooms = result.Status == OpStatus.Ok ? ChatWireMapper.ToWireRoomSummaries(result.Rooms) : [];
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Rooms = [];
            });
    }

    /// <summary>Opcode <c>0x2022</c>. Synchronizes state-based timeline deltas for a room.</summary>
    [PacketOpcode(ChatOpCode.SyncRoom)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSyncRoomAsync(IPacketContext<SyncRoom> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        long sinceModSeq = context.Packet.SinceModSeq;
        int limit = context.Packet.Limit;
        long lowestHeldSeq = context.Packet.LowestHeldSeq;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SyncRoom, SyncRoomReply, (IRoomSyncService Sync, RoomId RoomId, long SinceModSeq, int Limit, long LowestHeldSeq), SyncRoomResult>(
            context,
            _registry,
            (_sync, roomId, sinceModSeq, limit, lowestHeldSeq),
            static (rc, state, ct) => state.Sync.SyncRoomAsync(rc, state.RoomId, state.SinceModSeq, state.Limit, state.LowestHeldSeq, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.HasMore = result.HasMore;
                reply.Messages = result.Status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(result.Messages) : [];
                reply.ClearedUpToSeq = result.ClearedUpToSeq;
                reply.HiddenMessageIds = ChatWireMapper.CopyIds(result.HiddenMessageIds);
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.HasMore = false;
                reply.Messages = [];
                reply.ClearedUpToSeq = 0;
                reply.HiddenMessageIds = [];
            });
    }

    /// <summary>Opcode <c>0x2024</c>. Fetches older messages before a room sequence, or around a message.</summary>
    [PacketOpcode(ChatOpCode.GetRoomHistory)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleGetRoomHistoryAsync(IPacketContext<GetRoomHistory> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        long beforeRoomSeq = context.Packet.BeforeRoomSeq;
        int limit = context.Packet.Limit;
        Guid around = context.Packet.AroundMessageId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetRoomHistory, GetRoomHistoryReply, (IRoomSyncService Sync, RoomId RoomId, long BeforeRoomSeq, int Limit, Guid Around), GetRoomHistoryResult>(
            context,
            _registry,
            (_sync, roomId, beforeRoomSeq, limit, around),
            static (rc, state, ct) => state.Around == Guid.Empty
                ? state.Sync.GetRoomHistoryAsync(rc, state.RoomId, state.BeforeRoomSeq, state.Limit, ct)
                : state.Sync.GetRoomHistoryAroundAsync(rc, state.RoomId, new MessageId(state.Around), state.Limit, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.HasMore = result.HasMore;
                reply.Messages = result.Status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(result.Messages) : [];
                reply.BeforeRoomSeq = result.BeforeRoomSeq;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.HasMore = false;
                reply.Messages = [];
                reply.BeforeRoomSeq = 0;
            });
    }
}
