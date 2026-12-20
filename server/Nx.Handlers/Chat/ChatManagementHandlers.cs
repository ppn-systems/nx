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
    public async ValueTask HandleListRoomMembersAsync(IPacketContext<ListRoomMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendListRoomMembersReplyAsync(sender, OpStatus.Unauthorized, roomGuid, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> members) = await _moderation
            .ListRoomMembersAsync(rc, roomId, ct)
            .ConfigureAwait(false);

        RoomMemberWire[] wires = status == OpStatus.Ok ? ChatWireMapper.ToWireRoomMembers(members) : [];
        await SendListRoomMembersReplyAsync(sender, status, roomGuid, wires, ct).ConfigureAwait(false);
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
    public async ValueTask HandleSearchRoomMessagesAsync(IPacketContext<SearchRoomMessages> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        string query = context.Packet.Query;
        MemberId? senderFilter = context.Packet.SenderMemberId == Guid.Empty ? null : new MemberId(context.Packet.SenderMemberId);
        int limit = context.Packet.Limit;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendSearchReplyAsync(sender, OpStatus.Unauthorized, roomGuid, [], ct).ConfigureAwait(false);
            return;
        }

        if (!WireTimestamp.TryFromOptionalUnixMs(context.Packet.FromUnixMs, out DateTimeOffset? fromUtc)
            || !WireTimestamp.TryFromOptionalUnixMs(context.Packet.ToUnixMs, out DateTimeOffset? toUtc)
            || !WireTimestamp.TryFromOptionalUnixMs(context.Packet.BeforeUnixMs, out DateTimeOffset? beforeUtc))
        {
            await SendSearchReplyAsync(sender, OpStatus.Invalid, roomGuid, [], ct).ConfigureAwait(false);
            return;
        }

        SearchCursor? before = beforeUtc is { } beforeAt ? new SearchCursor(beforeAt, new MessageId(context.Packet.BeforeMessageId)) : null;
        (OpStatus status, IReadOnlyList<MessageRecord> messages) = await _preferences
            .SearchRoomMessagesAsync(rc, roomId, query, senderFilter, fromUtc, toUtc, limit, before, ct)
            .ConfigureAwait(false);

        MessageWire[] wires = status == OpStatus.Ok ? ChatWireMapper.ToWireMessages(messages) : [];
        await SendSearchReplyAsync(sender, status, roomGuid, wires, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2054</c>. Lists mutual groups shared with a peer member.</summary>
    [PacketOpcode(ChatOpCode.ListMutualGroups)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleListMutualGroupsAsync(IPacketContext<ListMutualGroups> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid peerGuid = context.Packet.PeerMemberId;
        MemberId peerId = new(peerGuid);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendMutualGroupsReplyAsync(sender, OpStatus.Unauthorized, peerGuid, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<RoomSummaryRecord> rooms) = await _preferences
            .ListMutualGroupsAsync(rc, peerId, ct)
            .ConfigureAwait(false);

        MutualGroupWire[] wires = status == OpStatus.Ok ? ChatWireMapper.ToWireMutualGroups(rooms) : [];
        await SendMutualGroupsReplyAsync(sender, status, peerGuid, wires, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2056</c>. Lists notes and reminders on a room's board.</summary>
    [PacketOpcode(ChatOpCode.ListRoomBoardItems)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleListRoomBoardItemsAsync(IPacketContext<ListRoomBoardItems> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendBoardItemsReplyAsync(sender, OpStatus.Unauthorized, roomGuid, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<RoomBoardItemRecord> items) = await _board
            .ListRoomBoardItemsAsync(rc, roomId, ct)
            .ConfigureAwait(false);

        RoomBoardItemWire[] wires = status == OpStatus.Ok ? ChatWireMapper.ToWireBoardItems(items) : [];
        await SendBoardItemsReplyAsync(sender, status, roomGuid, wires, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2058</c>. Creates or updates a board note or reminder.</summary>
    [PacketOpcode(ChatOpCode.UpsertRoomBoardItem)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleUpsertRoomBoardItemAsync(IPacketContext<UpsertRoomBoardItem> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        BoardItemId? itemId = context.Packet.ItemId == Guid.Empty ? null : new BoardItemId(context.Packet.ItemId);
        RoomId roomId = new(context.Packet.RoomId);
        RoomBoardItemKind kind = context.Packet.Kind;
        string title = context.Packet.Title;
        string content = context.Packet.Content;
        bool isPinned = context.Packet.IsPinned;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendUpsertBoardReplyAsync(sender, OpStatus.Unauthorized, RoomBoardItemWire.Create(), ct).ConfigureAwait(false);
            return;
        }

        if (!WireTimestamp.TryFromOptionalUnixMs(context.Packet.DueAtUnixMs, out DateTimeOffset? dueAt))
        {
            await SendUpsertBoardReplyAsync(sender, OpStatus.Invalid, RoomBoardItemWire.Create(), ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, RoomBoardItemRecord? item) = await _board
            .UpsertRoomBoardItemAsync(rc, itemId, roomId, kind, title, content, dueAt, isPinned, ct)
            .ConfigureAwait(false);

        RoomBoardItemWire wire = status == OpStatus.Ok && item is not null
            ? ChatWireMapper.ToWireBoardItem(item)
            : RoomBoardItemWire.Create();
        await SendUpsertBoardReplyAsync(sender, status, wire, ct).ConfigureAwait(false);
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

    private static ValueTask SendListRoomMembersReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roomId,
        RoomMemberWire[] members,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListRoomMembersReply, (OpStatus Status, Guid RoomId, RoomMemberWire[] Members)>(
            sender,
            (status, roomId, members),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomId;
                reply.Members = state.Members;
            },
            ct);

    private static ValueTask SendSearchReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roomId,
        MessageWire[] messages,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<SearchRoomMessagesReply, (OpStatus Status, Guid RoomId, MessageWire[] Messages)>(
            sender,
            (status, roomId, messages),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomId;
                reply.Messages = state.Messages;
            },
            ct);

    private static ValueTask SendMutualGroupsReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid peerMemberId,
        MutualGroupWire[] rooms,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListMutualGroupsReply, (OpStatus Status, Guid PeerMemberId, MutualGroupWire[] Rooms)>(
            sender,
            (status, peerMemberId, rooms),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.PeerMemberId = state.PeerMemberId;
                reply.Rooms = state.Rooms;
            },
            ct);

    private static ValueTask SendBoardItemsReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roomId,
        RoomBoardItemWire[] items,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListRoomBoardItemsReply, (OpStatus Status, Guid RoomId, RoomBoardItemWire[] Items)>(
            sender,
            (status, roomId, items),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RoomId = state.RoomId;
                reply.Items = state.Items;
            },
            ct);

    private static ValueTask SendUpsertBoardReplyAsync(
        IPacketSender sender,
        OpStatus status,
        RoomBoardItemWire item,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<UpsertRoomBoardItemReply, (OpStatus Status, RoomBoardItemWire Item)>(
            sender,
            (status, item),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Item = state.Item;
            },
            ct);
}
