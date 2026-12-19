// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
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
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles read-only audited oversee-mode packets.</summary>
[PacketHandler("Nx.Chat.Oversee")]
public sealed class ChatOverseeHandlers
{
    private readonly IRoomOverseeService _oversee;
    private readonly ConnectionRegistry _registry;

    internal ChatOverseeHandlers(IRoomOverseeService oversee, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(oversee);
        ArgumentNullException.ThrowIfNull(registry);
        _oversee = oversee;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2070</c>. Lists non-member channels reviewable in read-only oversee mode (audited).</summary>
    [PacketOpcode(ChatOpCode.ListOverseeRooms)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(10_000)]
    // No [RequirePermission]: OrganizationScopeMiddleware would answer a denial with a generic MutationResult, which a client awaiting
    // the typed reply never sees (same constraint as AuditLogHandlers). RoomOverseeService.CheckCallerAsync enforces
    // compliance.oversee.read fail-closed before any store call and the typed reply carries OpStatus.Forbidden.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed audited read must reply OpStatus.Fault with an empty payload, never a partial result.")]
    public async ValueTask HandleListOverseeRoomsAsync(IPacketContext<ListOverseeRooms> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        RoomId afterRoomId = new(context.Packet.AfterRoomId);
        int limit = context.Packet.Limit;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendOverseeRoomsFailureAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        OverseeRoomsResult result;
        try
        {
            result = await _oversee.ListOverseeRoomsAsync(rc, afterRoomId, limit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            await SendOverseeRoomsFailureAsync(sender, OpStatus.Fault, ct).ConfigureAwait(false);
            return;
        }

        await SendOverseeRoomsAsync(sender, result, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2072</c>. Reads a page of a non-member channel's history in read-only oversee mode (audited).</summary>
    [PacketOpcode(ChatOpCode.ReadOverseeRoomHistory)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(10_000)]
    // No [RequirePermission]: OrganizationScopeMiddleware would answer a denial with a generic MutationResult, which a client awaiting
    // the typed reply never sees (same constraint as AuditLogHandlers). RoomOverseeService.CheckCallerAsync enforces
    // compliance.oversee.read fail-closed before any store call and the typed reply carries OpStatus.Forbidden.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed audited read must reply OpStatus.Fault with an empty payload, never a partial result.")]
    public async ValueTask HandleReadOverseeRoomHistoryAsync(IPacketContext<ReadOverseeRoomHistory> context)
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
            await SendOverseeHistoryFailureAsync(sender, OpStatus.Unauthorized, roomGuid, ct).ConfigureAwait(false);
            return;
        }

        OverseeHistoryResult result;
        try
        {
            result = await _oversee.ReadOverseeRoomHistoryAsync(rc, roomId, beforeRoomSeq, limit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            await SendOverseeHistoryFailureAsync(sender, OpStatus.Fault, roomGuid, ct).ConfigureAwait(false);
            return;
        }

        await SendOverseeHistoryAsync(sender, result, roomGuid, ct).ConfigureAwait(false);
    }

    private static ValueTask SendOverseeRoomsFailureAsync(IPacketSender sender, OpStatus status, CancellationToken ct)
        => PacketReplies.ReplyAsync<ListOverseeRoomsReply, OpStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.HasMore = false;
                reply.Rooms = [];
            },
            ct);

    private static ValueTask SendOverseeHistoryFailureAsync(IPacketSender sender, OpStatus status, Guid roomGuid, CancellationToken ct)
        => PacketReplies.ReplyAsync<ReadOverseeRoomHistoryReply, (OpStatus Status, Guid RoomGuid)>(
            sender,
            (status, roomGuid),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomGuid;
                reply.HasMore = false;
                reply.Messages = [];
            },
            ct);

    private static ValueTask SendOverseeRoomsAsync(IPacketSender sender, OverseeRoomsResult result, CancellationToken ct)
        => PacketReplies.ReplyAsync<ListOverseeRoomsReply, OverseeRoomsResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.HasMore = state.Status == OpStatus.Ok && state.HasMore;
                reply.Rooms = state.Status == OpStatus.Ok ? ChatWireMapper.ToWireOverseeRooms(state.Rooms) : [];
            },
            ct);

    private static ValueTask SendOverseeHistoryAsync(IPacketSender sender, OverseeHistoryResult result, Guid roomGuid, CancellationToken ct)
        => PacketReplies.ReplyAsync<ReadOverseeRoomHistoryReply, (OverseeHistoryResult Result, Guid RoomGuid)>(
            sender,
            (result, roomGuid),
            static (reply, state) =>
            {
                reply.Status = state.Result.Status;
                reply.RoomId = state.RoomGuid;
                reply.HasMore = state.Result.Status == OpStatus.Ok && state.Result.HasMore;
                reply.Messages = state.Result.Status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(state.Result.Messages) : [];
            },
            ct);
}
