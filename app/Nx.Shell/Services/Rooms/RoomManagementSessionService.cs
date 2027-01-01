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
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Conversations;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Storage;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Rooms;

/// <summary>Room members, preferences, search, board and attachment messages over the socket.</summary>
internal sealed class RoomManagementSessionService : IRoomManagementWorkspaceSession
{
    private readonly IRoomSocketClient _rooms;
    private readonly IChatMessageSocketClient _messages;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly MessageSearchSessionService _search;
    private readonly AttachmentSessionService _attachments;
    private readonly ChannelRoomStore _channelRooms;
    private readonly ILocalWorkspaceStore _store;
    private readonly Action<Guid, long> _keepCleared;

    public RoomManagementSessionService(
        IRoomSocketClient rooms,
        IChatMessageSocketClient messages,
        IChannelMessageSocketClient channelMessages,
        WorkspaceObjectTransferService objectTransfer,
        LocalizationService localization,
        TimeProvider time,
        IWorkspaceSessionState state,
        ChannelRoomStore channelRooms,
        ILocalWorkspaceStore store,
        Action<Guid, long> keepCleared)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(channelMessages);
        ArgumentNullException.ThrowIfNull(objectTransfer);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(keepCleared);
        _keepCleared = keepCleared;
        _rooms = rooms;
        _messages = messages;
        _objectTransfer = objectTransfer;
        _loc = localization;
        _time = time;
        _channelRooms = channelRooms;
        _store = store;
        _search = new MessageSearchSessionService(messages, localization, state);
        _attachments = new AttachmentSessionService(messages, channelMessages, objectTransfer, channelRooms, store, state, time);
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

    public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
        => RefusableAsync(() => _rooms.LeaveRoomAsync(roomId, ct));

    public Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default)
        => RefusableAsync(() => _rooms.DeleteRoomAsync(roomId, ct));

    /// <inheritdoc />
    /// <remarks>Never raised here: the composite workspace session raises this event.</remarks>
    public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    /// <remarks>Never raised here: the composite workspace session raises this event.</remarks>
    public event Action<Guid, bool>? RoomRemoved
    {
        add { }
        remove { }
    }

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
        }

        return status;
    }

    public async Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        OpStatus status = await RefusableAsync(() => _rooms.ClearRoomHistoryForEveryoneAsync(roomId, upToRoomSeq, ct)).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.RemoveClearedAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);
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

    public async Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        if (_channelRooms.Contains(roomId))
        {
            // Omnichannel rooms are not Postgres rooms: "delete for me" stays in-memory only for them.
            return OpStatus.Ok;
        }

        OpStatus status = await RefusableAsync(() => _messages.HideMessageForMeAsync(roomId, messageId, ct)).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await _store.DeleteMessageAsync(roomId, messageId, ct).ConfigureAwait(false);
        }

        return status;
    }

    public Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default)
        => RefusableAsync(() => _messages.SetMessagePinnedAsync(roomId, messageId, isPinned, ct));

    public Task<MessageSearchPage> SearchRoomMessagesAsync(Guid roomId, string query, Guid? senderMemberId = null, DateTimeOffset? fromUtc = null, DateTimeOffset? toUtc = null, int limit = 30, MessageSearchCursor? before = null, CancellationToken ct = default)
        => _search.SearchRoomMessagesAsync(roomId, query, senderMemberId, fromUtc, toUtc, limit, before, ct);

    public Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
        => _search.LoadRoomHistoryAsync(roomId, beforeRoomSeq, limit, ct);

    public Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
        => _search.LoadRoomHistoryAroundAsync(roomId, messageId, limit, ct);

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

    public Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
        => _attachments.SendAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, ct);

    public Task<ChatMessageItem> RepeatAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
        => _attachments.SendAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, ct, repeat: true);

    public Task<ChatMessageItem> ForwardAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        ChatAttachmentPreview attachment,
        string captionBody,
        CancellationToken ct = default)
        => _attachments.ForwardAsync(roomId, clientMessageId, attachment, captionBody, ct);

    public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.DownloadBytesAsync(objectId, ct);

    public bool IsObjectCachedLocally(Guid objectId) => _objectTransfer.IsCached(objectId);

    public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.TryReadCachedAsync(objectId, ct);

    // A blank author is what an erasure leaves. Every opening of the board reads it again, in the language of then.
    private RoomBoardEntryItem MapBoardItem(RoomBoardItemSnapshot snapshot)
    {
        RoomBoardEntryItem item = WorkspaceModelMapper.MapBoardItem(snapshot);
        return string.IsNullOrWhiteSpace(item.AuthorName) ? item with { AuthorName = _loc.Get("ErasedMemberName") } : item;
    }

    // A mutation throws for a rate limit; the member is told why, like every other refusal.
    private static Task<OpStatus> RefusableAsync(Func<Task<OpStatus>> call)
        => SocketCallGuard.RefusableAsync(call, static status => status);
}
