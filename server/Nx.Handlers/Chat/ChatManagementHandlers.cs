// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.C2S;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles room moderation, preference, search, and board packets.</summary>
[PacketHandler("Nx.Chat.Management")]
public sealed class ChatManagementHandlers
{
    private readonly IRoomModerationService _moderation;
    private readonly IRoomPreferenceService _preferences;
    private readonly IRoomBoardService _board;
    private readonly ConnectionRegistry _registry;

    internal ChatManagementHandlers(IRoomModerationService moderation, IRoomPreferenceService preferences, IRoomBoardService board, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(moderation);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(registry);
        _moderation = moderation;
        _preferences = preferences;
        _board = board;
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

    /// <summary>Opcode <c>0x2056</c>. Lists notes and reminders on a room's board.</summary>
    [PacketOpcode(ChatOpCode.ListRoomBoardItems)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleListRoomBoardItemsAsync(IPacketContext<ListRoomBoardItems> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListRoomBoardItems, ListRoomBoardItemsReply, (IRoomBoardService Board, RoomId RoomId, Guid RoomGuid), (OpStatus Status, IReadOnlyList<RoomBoardItemRecord> Items, Guid RoomGuid)>(
            context,
            _registry,
            (_board, roomId, roomGuid),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<RoomBoardItemRecord> items) = await state.Board
                    .ListRoomBoardItemsAsync(rc, state.RoomId, ct)
                    .ConfigureAwait(false);
                return (status, items, state.RoomGuid);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RoomId = res.RoomGuid;
                reply.Items = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireBoardItems(res.Items) : [];
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RoomId = state.RoomGuid;
                reply.Items = [];
            });
    }

    /// <summary>Opcode <c>0x2058</c>. Creates or updates a board note or reminder.</summary>
    [PacketOpcode(ChatOpCode.UpsertRoomBoardItem)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleUpsertRoomBoardItemAsync(IPacketContext<UpsertRoomBoardItem> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        BoardItemId? itemId = context.Packet.ItemId == Guid.Empty ? null : new BoardItemId(context.Packet.ItemId);
        RoomId roomId = new(context.Packet.RoomId);
        RoomBoardItemKind kind = context.Packet.Kind;
        string title = context.Packet.Title;
        string content = context.Packet.Content;
        bool isPinned = context.Packet.IsPinned;
        long dueAtUnixMs = context.Packet.DueAtUnixMs;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<UpsertRoomBoardItem, UpsertRoomBoardItemReply, (IRoomBoardService Board, BoardItemId? ItemId, RoomId RoomId, RoomBoardItemKind Kind, string Title, string Content, bool IsPinned, long DueAtUnixMs), (OpStatus Status, RoomBoardItemRecord? Item)>(
            context,
            _registry,
            (_board, itemId, roomId, kind, title, content, isPinned, dueAtUnixMs),
            static async (rc, state, ct) =>
            {
                if (!WireTimestamp.TryFromOptionalUnixMs(state.DueAtUnixMs, out DateTimeOffset? dueAt))
                {
                    return (OpStatus.Invalid, null);
                }

                (OpStatus status, RoomBoardItemRecord? item) = await state.Board
                    .UpsertRoomBoardItemAsync(rc, state.ItemId, state.RoomId, state.Kind, state.Title, state.Content, dueAt, state.IsPinned, ct)
                    .ConfigureAwait(false);
                return (status, item);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Item = res.Status == OpStatus.Ok && res.Item is not null
                    ? ChatWireMapper.ToWireBoardItem(res.Item)
                    : RoomBoardItemWire.Create();
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Item = RoomBoardItemWire.Create();
            });
    }

    /// <summary>Opcode <c>0x205A</c>. Deletes a board note or reminder.</summary>
    [PacketOpcode(ChatOpCode.DeleteRoomBoardItem)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleDeleteRoomBoardItemAsync(IPacketContext<DeleteRoomBoardItem> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        BoardItemId itemId = new(context.Packet.ItemId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_board, roomId, itemId),
            static (rc, state, ct) => state._board.DeleteRoomBoardItemAsync(rc, state.roomId, state.itemId, ct));
    }
}
