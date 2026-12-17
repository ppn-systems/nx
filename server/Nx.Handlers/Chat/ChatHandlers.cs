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

/// <summary>
/// Handles internal chat room, messaging, read-cursor, and sync packets (<c>0x2000–0x2FFF</c>).
/// </summary>
[PacketHandler("Nx.Chat")]
public sealed class ChatHandlers
{
    private readonly IChatRoomService _chatService;
    private readonly ConnectionRegistry _registry;

    internal ChatHandlers(IChatRoomService chatService, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(chatService);
        ArgumentNullException.ThrowIfNull(registry);
        _chatService = chatService;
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

        OpenRoomResult result = await _chatService.OpenDirectRoomAsync(rc, peerMemberId, ct).ConfigureAwait(false);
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

        OpenRoomResult result = await _chatService.CreateChannelAsync(rc, command, ct).ConfigureAwait(false);
        await SendOpenRoomResultAsync(sender, result, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2004</c>. Joins a public channel in the caller's organization.</summary>
    [PacketOpcode(ChatOpCode.JoinPublicChannel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatChannelJoinPublic)]
    public async ValueTask HandleJoinPublicChannelAsync(IPacketContext<JoinPublicChannel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        RoomId roomId = new(context.Packet.RoomId);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, ChatOpCode.JoinPublicChannel, ct)
                .ConfigureAwait(false);
            return;
        }

        OpStatus status = await _chatService.JoinPublicChannelAsync(rc, roomId, ct).ConfigureAwait(false);
        await PacketReplies.SendMutationAsync(sender, status, ChatOpCode.JoinPublicChannel, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2006</c>. Adds organization members to a channel.</summary>
    [PacketOpcode(ChatOpCode.AddRoomMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatRoomManageMembers)]
    public async ValueTask HandleAddRoomMembersAsync(IPacketContext<AddRoomMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        RoomId roomId = new(context.Packet.RoomId);
        IReadOnlyList<MemberId> memberIds = ChatWireMapper.ToMemberIdList(context.Packet.MemberIds);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, ChatOpCode.AddRoomMembers, ct)
                .ConfigureAwait(false);
            return;
        }

        OpStatus status = await _chatService.AddRoomMembersAsync(rc, roomId, memberIds, ct).ConfigureAwait(false);
        await PacketReplies.SendMutationAsync(sender, status, ChatOpCode.AddRoomMembers, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2008</c>. Leaves a non-managed channel.</summary>
    [PacketOpcode(ChatOpCode.LeaveRoom)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleLeaveRoomAsync(IPacketContext<LeaveRoom> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        RoomId roomId = new(context.Packet.RoomId);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, ChatOpCode.LeaveRoom, ct)
                .ConfigureAwait(false);
            return;
        }

        OpStatus status = await _chatService.LeaveRoomAsync(rc, roomId, ct).ConfigureAwait(false);
        await PacketReplies.SendMutationAsync(sender, status, ChatOpCode.LeaveRoom, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2010</c>. Sends a message (or inline quote-reply) idempotently.</summary>
    [PacketOpcode(ChatOpCode.SendMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatMessagePost)]
    public async ValueTask HandleSendMessageAsync(IPacketContext<SendMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid roomGuid = context.Packet.RoomId;
        Guid clientMsgGuid = context.Packet.ClientMessageId;
        SendMessageCommand command = ChatWireMapper.ToSendMessageCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendMessageErrorAsync(sender, OpStatus.Unauthorized, roomGuid, clientMsgGuid, ct)
                .ConfigureAwait(false);
            return;
        }

        SendMessageResult result = await _chatService.SendMessageAsync(rc, command, ct).ConfigureAwait(false);

        PacketScope<SendMessageReply> lease = PacketFactory<SendMessageReply>.Acquire();
        try
        {
            SendMessageReply reply = lease.Value;
            reply.Status = result.Status;
            reply.RoomId = result.Status == OpStatus.Ok ? result.RoomId.Value : roomGuid;
            reply.ClientMessageId = result.Status == OpStatus.Ok ? result.ClientMessageId : clientMsgGuid;
            reply.MessageId = result.MessageId.Value;
            reply.RoomSeq = result.RoomSeq;
            reply.CreatedAtUnixMs = result.Status == OpStatus.Ok ? result.CreatedAtUtc.ToUnixTimeMilliseconds() : 0L;
            await sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>Opcode <c>0x2012</c>. Advances the caller's monotonic read cursor in a room.</summary>
    [PacketOpcode(ChatOpCode.MarkRoomRead)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleMarkRoomReadAsync(IPacketContext<MarkRoomRead> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        RoomId roomId = new(context.Packet.RoomId);
        long upToSeq = context.Packet.UpToRoomSeq;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, ChatOpCode.MarkRoomRead, ct)
                .ConfigureAwait(false);
            return;
        }

        OpStatus status = await _chatService.MarkRoomReadAsync(rc, roomId, upToSeq, ct).ConfigureAwait(false);
        await PacketReplies.SendMutationAsync(sender, status, ChatOpCode.MarkRoomRead, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2020</c>. Synchronizes the caller's authoritative room list and unread state.</summary>
    [PacketOpcode(ChatOpCode.SyncRooms)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleSyncRoomsAsync(IPacketContext<SyncRooms> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendSyncRoomsErrorAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        SyncRoomsResult result = await _chatService.SyncRoomsAsync(rc, ct).ConfigureAwait(false);

        PacketScope<SyncRoomsReply> lease = PacketFactory<SyncRoomsReply>.Acquire();
        try
        {
            SyncRoomsReply reply = lease.Value;
            reply.Status = result.Status;
            reply.Rooms = result.Status == OpStatus.Ok ? ChatWireMapper.ToWireRoomSummaries(result.Rooms) : [];
            await sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>Opcode <c>0x2022</c>. Synchronizes state-based timeline deltas for a room.</summary>
    [PacketOpcode(ChatOpCode.SyncRoom)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleSyncRoomAsync(IPacketContext<SyncRoom> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        long sinceModSeq = context.Packet.SinceModSeq;
        int limit = context.Packet.Limit;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendSyncRoomErrorAsync(sender, OpStatus.Unauthorized, roomGuid, ct).ConfigureAwait(false);
            return;
        }

        SyncRoomResult result = await _chatService.SyncRoomAsync(rc, roomId, sinceModSeq, limit, ct).ConfigureAwait(false);

        PacketScope<SyncRoomReply> lease = PacketFactory<SyncRoomReply>.Acquire();
        try
        {
            SyncRoomReply reply = lease.Value;
            reply.Status = result.Status;
            reply.RoomId = roomGuid;
            reply.HeadSeq = result.HeadSeq;
            reply.Limited = result.Limited;
            reply.Messages = result.Status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(result.Messages) : [];
            await sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>Opcode <c>0x2024</c>. Fetches older messages strictly before a room sequence.</summary>
    [PacketOpcode(ChatOpCode.GetRoomHistory)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 15)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleGetRoomHistoryAsync(IPacketContext<GetRoomHistory> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        long beforeRoomSeq = context.Packet.BeforeRoomSeq;
        int limit = context.Packet.Limit;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendHistoryErrorAsync(sender, OpStatus.Unauthorized, roomGuid, ct).ConfigureAwait(false);
            return;
        }

        GetRoomHistoryResult result = await _chatService
            .GetRoomHistoryAsync(rc, roomId, beforeRoomSeq, limit, ct)
            .ConfigureAwait(false);

        PacketScope<GetRoomHistoryReply> lease = PacketFactory<GetRoomHistoryReply>.Acquire();
        try
        {
            GetRoomHistoryReply reply = lease.Value;
            reply.Status = result.Status;
            reply.RoomId = roomGuid;
            reply.HasMore = result.HasMore;
            reply.Messages = result.Status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(result.Messages) : [];
            await sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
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
                reply.Created = false;
                reply.LastSeq = 0;
                reply.MetadataVersion = 0;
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
                reply.Created = res.Created;
                reply.LastSeq = res.LastSeq;
                reply.MetadataVersion = res.MetadataVersion;
            },
            ct);

    private static ValueTask SendMessageErrorAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roomId,
        Guid clientMessageId,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<SendMessageReply, (OpStatus Status, Guid RoomId, Guid ClientMessageId)>(
            sender,
            (status, roomId, clientMessageId),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomId;
                reply.ClientMessageId = state.ClientMessageId;
                reply.MessageId = Guid.Empty;
                reply.RoomSeq = 0;
                reply.CreatedAtUnixMs = 0;
            },
            ct);

    private static ValueTask SendSyncRoomsErrorAsync(IPacketSender sender, OpStatus status, CancellationToken ct)
        => PacketReplies.ReplyAsync<SyncRoomsReply, OpStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.Rooms = [];
            },
            ct);

    private static ValueTask SendSyncRoomErrorAsync(IPacketSender sender, OpStatus status, Guid roomId, CancellationToken ct)
        => PacketReplies.ReplyAsync<SyncRoomReply, (OpStatus Status, Guid RoomId)>(
            sender,
            (status, roomId),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomId;
                reply.HeadSeq = 0;
                reply.Limited = false;
                reply.Messages = [];
            },
            ct);

    private static ValueTask SendHistoryErrorAsync(IPacketSender sender, OpStatus status, Guid roomId, CancellationToken ct)
        => PacketReplies.ReplyAsync<GetRoomHistoryReply, (OpStatus Status, Guid RoomId)>(
            sender,
            (status, roomId),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomId;
                reply.HasMore = false;
                reply.Messages = [];
            },
            ct);
}
