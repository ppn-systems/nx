// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Room moderation, profile/management, preferences, pins, search, mutual groups, and board operations.
/// </summary>
public interface IRoomManagementSocketClient
{
    /// <summary>Lists members of a room.</summary>
    Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> ListRoomMembersAsync(
        Guid roomId,
        CancellationToken ct = default);

    /// <summary>Removes a member from a group or channel.</summary>
    Task<OpStatus> RemoveRoomMemberAsync(Guid roomId, Guid targetMemberId, CancellationToken ct = default);

    /// <summary>Promotes or demotes a room member's role.</summary>
    Task<OpStatus> SetRoomMemberRoleAsync(
        Guid roomId,
        Guid targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default);

    /// <summary>Updates a group or channel's name, topic, and S3 avatar object identifier.</summary>
    Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic = "",
        Guid avatarObjectId = default,
        CancellationToken ct = default);

    /// <summary>Updates group management policies and disappearing message lifetime.</summary>
    Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default);

    /// <summary>Archives/deletes a group or channel.</summary>
    Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Updates personal pin, mute, and hide state for a conversation.</summary>
    Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default);

    /// <summary>Updates the caller's personal notification level for a conversation.</summary>
    Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default);

    /// <summary>Turns the room's "block sharing" deterrence flag on or off.</summary>
    Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default);

    /// <summary>Clears the caller's own visible history up to <paramref name="upToRoomSeq"/>.</summary>
    Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);

    /// <summary>Hides one message for the caller only.</summary>
    Task<OpStatus> HideMessageForMeAsync(
        Guid roomId,
        Guid messageId,
        CancellationToken ct = default);

    /// <summary>Pins or unpins a message in a room.</summary>
    Task<OpStatus> SetMessagePinnedAsync(
        Guid roomId,
        Guid messageId,
        bool isPinned,
        CancellationToken ct = default);

    /// <summary>
    /// Searches messages inside a room, or every room the caller belongs to when <paramref name="roomId"/> is empty.
    /// <paramref name="beforeUnixMs"/> and <paramref name="beforeMessageId"/> form a newest-first keyset cursor.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<ChatMessageSnapshot> Messages)> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid senderMemberId = default,
        long fromUnixMs = 0,
        long toUnixMs = 0,
        int limit = 50,
        long beforeUnixMs = 0,
        Guid beforeMessageId = default,
        CancellationToken ct = default);

    /// <summary>Lists mutual groups shared with <paramref name="peerMemberId"/>.</summary>
    Task<(OpStatus Status, IReadOnlyList<MutualGroupSnapshot> Groups)> ListMutualGroupsAsync(
        Guid peerMemberId,
        CancellationToken ct = default);

    /// <summary>Lists notes and reminders on a room's board.</summary>
    Task<(OpStatus Status, IReadOnlyList<RoomBoardItemSnapshot> Items)> ListRoomBoardItemsAsync(
        Guid roomId,
        CancellationToken ct = default);

    /// <summary>Creates or updates a note or reminder on a room's board.</summary>
    Task<(OpStatus Status, RoomBoardItemSnapshot? Item)> UpsertRoomBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        long dueAtUnixMs = 0,
        bool isPinned = false,
        CancellationToken ct = default);

    /// <summary>Deletes a note or reminder from a room's board.</summary>
    Task<OpStatus> DeleteRoomBoardItemAsync(Guid roomId, Guid itemId, CancellationToken ct = default);
}
