// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Oversee.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles read-only audited oversee-mode packets.</summary>
[PacketHandler("Nx.Chat.Oversee")]
public sealed class ChatOverseeHandlers
{
    private static readonly OverseeRoomsResult s_roomsFault = new() { Status = OpStatus.Fault };
    private static readonly OverseeHistoryResult s_historyFault = new() { Status = OpStatus.Fault };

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
    [PermissionCheckedByService(Permissions.ComplianceOverseeRead)]
    public ValueTask HandleListOverseeRoomsAsync(IPacketContext<ListOverseeRooms> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId afterRoomId = new(context.Packet.AfterRoomId);
        int limit = context.Packet.Limit;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListOverseeRooms, ListOverseeRoomsReply, (IRoomOverseeService Oversee, RoomId AfterRoomId, int Limit), OverseeRoomsResult>(
            context,
            _registry,
            (_oversee, afterRoomId, limit),
            static async (rc, state, ct) =>
            {
                try
                {
                    return await state.Oversee.ListOverseeRoomsAsync(rc, state.AfterRoomId, state.Limit, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    return s_roomsFault;
                }
            },
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.HasMore = state.Status == OpStatus.Ok && state.HasMore;
                reply.Rooms = state.Status == OpStatus.Ok ? ChatWireMapper.ToWireOverseeRooms(state.Rooms) : [];
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.HasMore = false;
                reply.Rooms = [];
            });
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
    [PermissionCheckedByService(Permissions.ComplianceOverseeRead)]
    public ValueTask HandleReadOverseeRoomHistoryAsync(IPacketContext<ReadOverseeRoomHistory> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        long beforeRoomSeq = context.Packet.BeforeRoomSeq;
        int limit = context.Packet.Limit;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ReadOverseeRoomHistory, ReadOverseeRoomHistoryReply, (IRoomOverseeService Oversee, RoomId RoomId, long BeforeRoomSeq, int Limit), OverseeHistoryResult>(
            context,
            _registry,
            (_oversee, roomId, beforeRoomSeq, limit),
            static async (rc, state, ct) =>
            {
                try
                {
                    return await state.Oversee
                        .ReadOverseeRoomHistoryAsync(rc, state.RoomId, state.BeforeRoomSeq, state.Limit, ct)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    return s_historyFault;
                }
            },
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.HasMore = result.Status == OpStatus.Ok && result.HasMore;
                reply.Messages = result.Status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(result.Messages) : [];
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.HasMore = false;
                reply.Messages = [];
            });
    }
}
