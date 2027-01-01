// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Rooms;

namespace Nx.Socket.Chat.Abstractions;

/// <summary>Rooms: creation, membership, management, board and the room list.</summary>
public interface IRoomSocketClient
{
    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    Task<OpenRoomOutcome> OpenDirectRoomAsync(
        Guid peerMemberId,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel in the authenticated member's organization.</summary>
    Task<OpenRoomOutcome> CreateChannelAsync(
        RoomKind kind,
        string name,
        string topic = "",
        RoomPostPolicy postPolicy = RoomPostPolicy.AllMembers,
        Guid[]? initialMemberIds = null,
        CancellationToken ct = default);

    /// <summary>
    /// Lists one page of the public channels that can be joined, by part of the name; an empty cursor asks for the
    /// first page.
    /// </summary>
    Task<PublicChannelsOutcome> ListPublicChannelsAsync(
        string query,
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Joins a public channel in the authenticated member's organization.</summary>
    Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Adds organization members to a channel.</summary>
    Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        Guid[] memberIds,
        CancellationToken ct = default);

    /// <summary>Leaves a non-managed channel.</summary>
    Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Synchronizes the member's authoritative room list and unread state.</summary>
    Task<SyncRoomsOutcome> SyncRoomsAsync(CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited room-list and read-state pushes.</summary>
    IDisposable SubscribeRoomListChanged(Action<ChatRoomListPush> callback);

    /// <summary>Subscribes to the pushes that say who is in a room, or a role in it, changed; the callback gets the room id.</summary>
    IDisposable SubscribeRoomMembersChanged(Action<Guid> callback);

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

    /// <summary>
    /// Clears a room's history for every member up to <paramref name="upToRoomSeq"/>. It cannot be undone; the server allows
    /// a group's owner and organization administrators, and either member of a direct chat.
    /// </summary>
    Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);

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
