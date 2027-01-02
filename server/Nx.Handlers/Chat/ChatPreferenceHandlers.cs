// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles personal room preference, message pin and hide, search, and mutual group packets.</summary>
[PacketHandler("Nx.Chat.Preferences")]
public sealed class ChatPreferenceHandlers
{
    private readonly IRoomPreferenceService _preferences;
    private readonly ConnectionRegistry _registry;

    internal ChatPreferenceHandlers(IRoomPreferenceService preferences, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(registry);
        _preferences = preferences;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x204C</c>. Updates personal pin, mute, and hide state for a room.</summary>
    [PacketOpcode(ChatOpCode.SetRoomPreference)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSetRoomPreferenceAsync(IPacketContext<SetRoomPreference> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        bool isPinned = context.Packet.IsPinned;
        long mutedUntil = context.Packet.MutedUntilUnixMs;
        bool isHidden = context.Packet.IsHidden;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_preferences, roomId, isPinned, mutedUntil, isHidden),
            static (rc, state, ct) => state._preferences.SetRoomPreferenceAsync(rc, state.roomId, state.isPinned, state.mutedUntil, state.isHidden, ct));
    }

    /// <summary>Opcode <c>0x2090</c>. Updates the caller's personal notification level for a room.</summary>
    [PacketOpcode(ChatOpCode.SetRoomNotifyLevel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSetRoomNotifyLevelAsync(IPacketContext<SetRoomNotifyLevel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        NotifyLevel level = context.Packet.Level;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_preferences, roomId, level),
            static (rc, state, ct) => state._preferences.SetRoomNotifyLevelAsync(rc, state.roomId, state.level, ct));
    }

    /// <summary>Opcode <c>0x204E</c>. Clears the caller's own visible history up to a sequence.</summary>
    [PacketOpcode(ChatOpCode.ClearRoomHistory)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleClearRoomHistoryAsync(IPacketContext<ClearRoomHistory> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        long upToSeq = context.Packet.UpToRoomSeq;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_preferences, roomId, upToSeq),
            static (rc, state, ct) => state._preferences.ClearRoomHistoryAsync(rc, state.roomId, state.upToSeq, ct));
    }

    /// <summary>Opcode <c>0x205C</c>. Hides one message for the caller only.</summary>
    [PacketOpcode(ChatOpCode.HideMessageForMe)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleHideMessageForMeAsync(IPacketContext<HideMessageForMe> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_preferences, roomId, messageId),
            static (rc, state, ct) => state._preferences.HideMessageForMeAsync(rc, state.roomId, state.messageId, ct));
    }

    /// <summary>Opcode <c>0x2050</c>. Pins or unpins a message in a room.</summary>
    [PacketOpcode(ChatOpCode.SetMessagePinned)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatMessagePin)]
    public ValueTask HandleSetMessagePinnedAsync(IPacketContext<SetMessagePinned> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        bool isPinned = context.Packet.IsPinned;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_preferences, roomId, messageId, isPinned),
            static (rc, state, ct) => state._preferences.SetMessagePinnedAsync(rc, state.roomId, state.messageId, state.isPinned, ct));
    }

    /// <summary>Opcode <c>0x2052</c>. Searches messages inside a room.</summary>
    [PacketOpcode(ChatOpCode.SearchRoomMessages)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSearchRoomMessagesAsync(IPacketContext<SearchRoomMessages> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        string query = context.Packet.Query;
        MemberId? senderFilter = context.Packet.SenderMemberId == Guid.Empty ? null : new MemberId(context.Packet.SenderMemberId);
        int limit = context.Packet.Limit;
        long fromUnixMs = context.Packet.FromUnixMs;
        long toUnixMs = context.Packet.ToUnixMs;
        long beforeUnixMs = context.Packet.BeforeUnixMs;
        Guid beforeMessageId = context.Packet.BeforeMessageId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SearchRoomMessages, SearchRoomMessagesReply, (IRoomPreferenceService Preferences, RoomId RoomId, Guid RoomGuid, string Query, MemberId? SenderFilter, int Limit, long FromUnixMs, long ToUnixMs, long BeforeUnixMs, Guid BeforeMessageId), (OpStatus Status, IReadOnlyList<MessageRecord> Messages, Guid RoomGuid)>(
            context,
            _registry,
            (_preferences, roomId, roomGuid, query, senderFilter, limit, fromUnixMs, toUnixMs, beforeUnixMs, beforeMessageId),
            static async (rc, state, ct) =>
            {
                if (!WireTimestamp.TryFromOptionalUnixMs(state.FromUnixMs, out DateTimeOffset? fromUtc)
                    || !WireTimestamp.TryFromOptionalUnixMs(state.ToUnixMs, out DateTimeOffset? toUtc)
                    || !WireTimestamp.TryFromOptionalUnixMs(state.BeforeUnixMs, out DateTimeOffset? beforeUtc))
                {
                    return (OpStatus.Invalid, [], state.RoomGuid);
                }

                SearchCursor? before = beforeUtc is { } beforeAt ? new SearchCursor(beforeAt, new MessageId(state.BeforeMessageId)) : null;
                (OpStatus status, IReadOnlyList<MessageRecord> messages) = await state.Preferences
                    .SearchRoomMessagesAsync(rc, state.RoomId, state.Query, state.SenderFilter, fromUtc, toUtc, state.Limit, before, ct)
                    .ConfigureAwait(false);
                return (status, messages, state.RoomGuid);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RoomId = res.RoomGuid;
                reply.Messages = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(res.Messages) : [];
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RoomId = state.RoomGuid;
                reply.Messages = [];
            });
    }

    /// <summary>Opcode <c>0x2054</c>. Lists mutual groups shared with a peer member.</summary>
    [PacketOpcode(ChatOpCode.ListMutualGroups)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleListMutualGroupsAsync(IPacketContext<ListMutualGroups> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid peerGuid = context.Packet.PeerMemberId;
        MemberId peerId = new(peerGuid);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListMutualGroups, ListMutualGroupsReply, (IRoomPreferenceService Preferences, MemberId PeerId, Guid PeerGuid), (OpStatus Status, IReadOnlyList<RoomSummaryRecord> Rooms, Guid PeerGuid)>(
            context,
            _registry,
            (_preferences, peerId, peerGuid),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<RoomSummaryRecord> rooms) = await state.Preferences
                    .ListMutualGroupsAsync(rc, state.PeerId, ct)
                    .ConfigureAwait(false);
                return (status, rooms, state.PeerGuid);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.PeerMemberId = res.PeerGuid;
                reply.Rooms = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireMutualGroups(res.Rooms) : [];
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.PeerMemberId = state.PeerGuid;
                reply.Rooms = [];
            });
    }
}
