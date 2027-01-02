// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles room member, profile, management, and deletion packets.</summary>
[PacketHandler("Nx.Chat.Moderation")]
public sealed class ChatModerationHandlers
{
    private readonly IRoomModerationService _moderation;
    private readonly ConnectionRegistry _registry;

    internal ChatModerationHandlers(IRoomModerationService moderation, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(moderation);
        ArgumentNullException.ThrowIfNull(registry);
        _moderation = moderation;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2040</c>. Lists members of a room.</summary>
    [PacketOpcode(ChatOpCode.ListRoomMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleListRoomMembersAsync(IPacketContext<ListRoomMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListRoomMembers, ListRoomMembersReply, (IRoomModerationService Moderation, RoomId RoomId, Guid RoomGuid), (OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members, Guid RoomGuid)>(
            context,
            _registry,
            (_moderation, roomId, roomGuid),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> members) = await state.Moderation
                    .ListRoomMembersAsync(rc, state.RoomId, ct)
                    .ConfigureAwait(false);
                return (status, members, state.RoomGuid);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RoomId = res.RoomGuid;
                reply.Members = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireRoomMembers(res.Members) : [];
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RoomId = state.RoomGuid;
                reply.Members = [];
            });
    }

    /// <summary>Opcode <c>0x2042</c>. Removes a member from a room.</summary>
    [PacketOpcode(ChatOpCode.RemoveRoomMember)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRemoveRoomMemberAsync(IPacketContext<RemoveRoomMember> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_moderation, roomId, targetMemberId),
            static (rc, state, ct) => state._moderation.RemoveRoomMemberAsync(rc, state.roomId, state.targetMemberId, ct));
    }

    /// <summary>Opcode <c>0x2044</c>. Sets a room member's role.</summary>
    [PacketOpcode(ChatOpCode.SetRoomMemberRole)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSetRoomMemberRoleAsync(IPacketContext<SetRoomMemberRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        RoomMemberRole role = context.Packet.Role;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_moderation, roomId, targetMemberId, role),
            static (rc, state, ct) => state._moderation.SetRoomMemberRoleAsync(rc, state.roomId, state.targetMemberId, state.role, ct));
    }

    /// <summary>Opcode <c>0x2046</c>. Updates room name, topic, and avatar.</summary>
    [PacketOpcode(ChatOpCode.UpdateRoomProfile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(15, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleUpdateRoomProfileAsync(IPacketContext<UpdateRoomProfile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        string name = context.Packet.Name;
        string topic = context.Packet.Topic;
        StorageObjectId? avatarId = context.Packet.AvatarObjectId == Guid.Empty ? null : new StorageObjectId(context.Packet.AvatarObjectId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_moderation, roomId, name, topic, avatarId),
            static (rc, state, ct) => state._moderation.UpdateRoomProfileAsync(rc, state.roomId, state.name, state.topic, state.avatarId, ct));
    }

    /// <summary>Opcode <c>0x2048</c>. Updates group management policies and disappearing message lifetime.</summary>
    [PacketOpcode(ChatOpCode.UpdateRoomManagement)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(15, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleUpdateRoomManagementAsync(IPacketContext<UpdateRoomManagement> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        RoomMemberPermissions perms = context.Packet.MemberPermissions;
        bool highlight = context.Packet.HighlightAdminMessages;
        bool allowHistory = context.Packet.AllowNewMemberHistory;
        int disappearingSeconds = context.Packet.DisappearingSeconds;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_moderation, roomId, perms, highlight, allowHistory, disappearingSeconds),
            static (rc, state, ct) => state._moderation.UpdateRoomManagementAsync(
                rc,
                state.roomId,
                state.perms,
                state.highlight,
                state.allowHistory,
                state.disappearingSeconds,
                ct));
    }

    /// <summary>Opcode <c>0x2092</c>. Turns the per-room "block sharing" deterrence flag on or off.</summary>
    [PacketOpcode(ChatOpCode.SetRoomBlockSharing)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(15, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSetRoomBlockSharingAsync(IPacketContext<SetRoomBlockSharing> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        bool isBlocked = context.Packet.IsBlocked;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_moderation, roomId, isBlocked),
            static (rc, state, ct) => state._moderation.SetRoomSharingBlockedAsync(rc, state.roomId, state.isBlocked, ct));
    }

    /// <summary>Opcode <c>0x20AE</c>. Clears the history of a group or a direct chat for every member up to a sequence.</summary>
    [PacketOpcode(ChatOpCode.ClearRoomHistoryForEveryone)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleClearRoomHistoryForEveryoneAsync(IPacketContext<ClearRoomHistoryForEveryone> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        long upToSeq = context.Packet.UpToRoomSeq;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_moderation, roomId, upToSeq),
            static (rc, state, ct) => state._moderation.ClearHistoryForEveryoneAsync(rc, state.roomId, state.upToSeq, ct));
    }

    /// <summary>Opcode <c>0x204A</c>. Deletes/archives a group or channel.</summary>
    [PacketOpcode(ChatOpCode.DeleteRoom)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleDeleteRoomAsync(IPacketContext<DeleteRoom> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_moderation, roomId),
            static (rc, state, ct) => state._moderation.DeleteRoomAsync(rc, state.roomId, ct));
    }
}
