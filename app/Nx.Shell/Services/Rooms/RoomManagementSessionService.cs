// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Conversations;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Storage;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Rooms;

/// <summary>Room members, profile, policies, deletion, the notification level, leaving, clearing of history, mutual groups and the board over the socket.</summary>
internal sealed class RoomManagementSessionService : IRoomManagementWorkspaceSession, IRoomBoardWorkspaceSession, IRoomPreferenceWorkspaceSession
{
    private readonly IRoomSocketClient _rooms;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly ILocalWorkspaceStore _store;
    private readonly Action<Guid, long> _keepCleared;
    private readonly RoomListPushService _roomList;
    private readonly Action _roomListStale;

    public RoomManagementSessionService(
        IRoomSocketClient rooms,
        WorkspaceObjectTransferService objectTransfer,
        LocalizationService localization,
        TimeProvider time,
        ILocalWorkspaceStore store,
        Action<Guid, long> keepCleared,
        RoomListPushService roomList,
        Action roomListStale)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(objectTransfer);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(keepCleared);
        ArgumentNullException.ThrowIfNull(roomList);
        ArgumentNullException.ThrowIfNull(roomListStale);
        _roomList = roomList;
        _roomListStale = roomListStale;
        _keepCleared = keepCleared;
        _rooms = rooms;
        _objectTransfer = objectTransfer;
        _loc = localization;
        _time = time;
        _store = store;
    }

    public Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        Guid[] raw = memberIds.Count == 0 ? [] : [.. memberIds];
        return RefusableAsync(() => _rooms.AddRoomMembersAsync(roomId, raw, ct));
    }

    public Task<OpStatus> RemoveRoomMemberAsync(Guid roomId, Guid targetMemberId, CancellationToken ct = default)
        => RefusableAsync(() => _rooms.RemoveRoomMemberAsync(roomId, targetMemberId, ct));

    public Task<OpStatus> SetRoomMemberRoleAsync(
        Guid roomId,
        Guid targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
        => RefusableAsync(() => _rooms.SetRoomMemberRoleAsync(roomId, targetMemberId, role, ct));

    public Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic,
        Guid avatarObjectId,
        CancellationToken ct = default)
        => _rooms.UpdateRoomProfileAsync(roomId, name, topic, avatarObjectId, ct);

    public Task<(OpStatus Status, Guid ObjectId)> UploadRoomAvatarAsync(
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default)
        => _objectTransfer.UploadAndCommitAsync(StorageObjectPurpose.RoomAvatar, roomId, file, ct);

    public Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
        => _rooms.UpdateRoomManagementAsync(
            roomId,
            memberPermissions,
            highlightAdminMessages,
            allowNewMemberHistory,
            disappearingSeconds,
            ct);

    public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged
    {
        add => _roomList.PreferencesChanged += value;
        remove => _roomList.PreferencesChanged -= value;
    }

    public event Action<Guid, bool>? RoomRemoved
    {
        add => _roomList.RoomRemoved += value;
        remove => _roomList.RoomRemoved -= value;
    }

    public event Action<Guid, long, int>? RoomReadStateUpdated;

    public void RaiseReadState(Guid roomId, long lastReadSeq, int mentionCount)
        => this.RoomReadStateUpdated?.Invoke(roomId, lastReadSeq, mentionCount);

    // Run as this device's own removal, so that the push it causes is not taken for somebody else's.
    public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
        => _roomList.RunOwnRemovalAsync(roomId, () => RefusableAsync(() => _rooms.LeaveRoomAsync(roomId, ct)));

    // Run as this device's own removal, so that the push it causes is not taken for somebody else's.
    public Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default)
        => _roomList.RunOwnRemovalAsync(roomId, () => RefusableAsync(() => _rooms.DeleteRoomAsync(roomId, ct)));

    public Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default)
        => _rooms.SetRoomNotifyLevelAsync(roomId, level, ct);

    public Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
        => _rooms.SetRoomPreferenceAsync(roomId, isPinned, mutedUntilUnixMs, isHidden, ct);

    public Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default)
        => _rooms.SetRoomSharingBlockedAsync(roomId, isBlocked, ct);

    public async Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        OpStatus status = await RefusableAsync(() => _rooms.ClearRoomHistoryAsync(roomId, upToRoomSeq, ct)).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.RemoveClearedAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);

            // The room list still previews the cleared history; the list the workspace loads again does not.
            _roomListStale();
        }

        return status;
    }

    public async Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        OpStatus status = await RefusableAsync(() => _rooms.ClearRoomHistoryForEveryoneAsync(roomId, upToRoomSeq, ct)).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.RemoveClearedAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);

            // The room list still previews the cleared history; the list the workspace loads again does not.
            _roomListStale();
        }

        return status;
    }

    // The server has cleared: a store that cannot write (a full disk) does not make that a failure.
    private async Task RemoveClearedAsync(Guid roomId, long upToRoomSeq, CancellationToken ct)
    {
        try
        {
            await _store.ClearRoomMessagesAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _keepCleared(roomId, upToRoomSeq);
        }
    }

    public async Task<IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(
        Guid peerMemberId,
        CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<MutualGroupSnapshot> rooms) = await _rooms
            .ListMutualGroupsAsync(peerMemberId, ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || rooms.Count == 0)
        {
            return [];
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        List<ConversationRoomItem> items = new(rooms.Count);
        for (int i = 0; i < rooms.Count; i++)
        {
            items.Add(WorkspaceModelMapper.MapMutualGroup(rooms[i], nowUtc));
        }

        return items;
    }

    public async Task<IReadOnlyList<RoomBoardEntryItem>> LoadRoomBoardItemsAsync(
        Guid roomId,
        CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<RoomBoardItemSnapshot> items) = await _rooms
            .ListRoomBoardItemsAsync(roomId, ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || items.Count == 0)
        {
            return [];
        }

        List<RoomBoardEntryItem> result = new(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            result.Add(this.MapBoardItem(items[i]));
        }

        return result;
    }

    public Task<(OpStatus Status, RoomBoardEntryItem? Item)> UpsertRoomBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => this.SendBoardItemAsync(itemId, roomId, kind, title, content, dueAtUtc, isPinned, ct),
            static status => (status, (RoomBoardEntryItem?)null));

    private async Task<(OpStatus Status, RoomBoardEntryItem? Item)> SendBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct)
    {
        (OpStatus status, RoomBoardItemSnapshot? snapshot) = await _rooms
            .UpsertRoomBoardItemAsync(
                itemId,
                roomId,
                kind,
                title,
                content,
                dueAtUtc?.ToUnixTimeMilliseconds() ?? 0L,
                isPinned,
                ct)
            .ConfigureAwait(false);

        return (status, snapshot is null ? null : this.MapBoardItem(snapshot));
    }

    public Task<OpStatus> DeleteRoomBoardItemAsync(Guid roomId, Guid itemId, CancellationToken ct = default)
        => RefusableAsync(() => _rooms.DeleteRoomBoardItemAsync(roomId, itemId, ct));

    // A blank author is what an erasure leaves. Every opening of the board reads it again, in the language of then.
    private RoomBoardEntryItem MapBoardItem(RoomBoardItemSnapshot snapshot)
    {
        RoomBoardEntryItem item = WorkspaceModelMapper.MapBoardItem(snapshot);
        return string.IsNullOrWhiteSpace(item.AuthorName) ? item with { AuthorName = _loc.ErasedMemberName } : item;
    }

    // A mutation throws for a rate limit; the member is told why, like every other refusal.
    private static Task<OpStatus> RefusableAsync(Func<Task<OpStatus>> call)
        => SocketCallGuard.RefusableAsync(call, static status => status);
}
