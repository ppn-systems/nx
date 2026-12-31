// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Storage;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public async Task<(OpStatus Status, MemberProfileModel? Profile)> GetMemberProfileAsync(Guid? targetMemberId = null, CancellationToken ct = default)
        => this.WithProfileNameLearnt(await _profile.GetMemberProfileAsync(targetMemberId, ct).ConfigureAwait(false));

    /// <inheritdoc />
    public Task<(OpStatus Status, MemberProfileModel? Profile)> ReadOwnProfileAsync(CancellationToken ct = default)
        => _profile.ReadOwnProfileAsync(ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, MemberProfileModel? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default)
        => _profile.UpdateOwnProfileAsync(
            displayName,
            bioDescription,
            gender,
            birthDay,
            birthMonth,
            birthYear,
            phoneNumber,
            avatarObjectId,
            coverObjectId,
            ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadProfileImageAsync(
        StorageObjectPurpose purpose,
        PickedMediaFile file,
        CancellationToken ct = default)
        => _profile.UploadProfileImageAsync(purpose, file, ct);

    /// <inheritdoc />
    public Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
        => _roomManagement.AddRoomMembersAsync(roomId, memberIds, ct);

    /// <inheritdoc />
    public Task<OpStatus> RemoveRoomMemberAsync(Guid roomId, Guid targetMemberId, CancellationToken ct = default)
        => _roomManagement.RemoveRoomMemberAsync(roomId, targetMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomMemberRoleAsync(
        Guid roomId,
        Guid targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
        => _roomManagement.SetRoomMemberRoleAsync(roomId, targetMemberId, role, ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic,
        Guid avatarObjectId,
        CancellationToken ct = default)
        => _roomManagement.UpdateRoomProfileAsync(roomId, name, topic, avatarObjectId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadRoomAvatarAsync(
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default)
        => _roomManagement.UploadRoomAvatarAsync(roomId, file, ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
        => _roomManagement.UpdateRoomManagementAsync(
            roomId,
            memberPermissions,
            highlightAdminMessages,
            allowNewMemberHistory,
            disappearingSeconds,
            ct);

    /// <inheritdoc />
    public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
        => _roomList.RunOwnRemovalAsync(roomId, () => _roomManagement.LeaveRoomAsync(roomId, ct));

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default)
        => _roomList.RunOwnRemovalAsync(roomId, () => _roomManagement.DeleteRoomAsync(roomId, ct));

    /// <inheritdoc />
    public Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
        => _channelRoomStore.Contains(roomId) || _inbox.TryGetListed(roomId, out _)
            ? _markers.ApplyPreferenceAsync(roomId, isPinned, mutedUntilUnixMs, ct)
            : _roomManagement.SetRoomPreferenceAsync(roomId, isPinned, mutedUntilUnixMs, isHidden, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default)
        => _roomManagement.SetRoomNotifyLevelAsync(roomId, level, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default)
        => _roomManagement.SetRoomSharingBlockedAsync(roomId, isBlocked, ct);

    /// <inheritdoc />
    public async Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        OpStatus status = await _roomManagement.ClearRoomHistoryAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            // The room list still previews the cleared history; the list the workspace loads again does not.
            _roomListStale?.Invoke();
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        OpStatus status = await _roomManagement.ClearRoomHistoryForEveryoneAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            _roomListStale?.Invoke();
        }

        return status;
    }

    /// <inheritdoc />
    public Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _roomManagement.HideMessageForMeAsync(roomId, messageId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default)
        => _roomManagement.SetMessagePinnedAsync(roomId, messageId, isPinned, ct);

    /// <inheritdoc />
    public async Task<MessageSearchPage> SearchRoomMessagesAsync(Guid roomId, string query, Guid? senderMemberId = null, DateTimeOffset? fromUtc = null, DateTimeOffset? toUtc = null, int limit = 30, MessageSearchCursor? before = null, CancellationToken ct = default)
    {
        MessageSearchPage page = await _roomManagement.SearchRoomMessagesAsync(roomId, query, senderMemberId, fromUtc, toUtc, limit, before, ct).ConfigureAwait(false);
        return page with { Messages = await this.NamedAsync(Task.FromResult(page.Messages), ct, waitBriefly: true).ConfigureAwait(false) };
    }

    /// <inheritdoc />
    public async Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
        => await this.TakeHistoryAsync(roomId, await _roomManagement.LoadRoomHistoryAsync(roomId, beforeRoomSeq, limit, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
        => await this.TakeHistoryAsync(roomId, await _roomManagement.LoadRoomHistoryAroundAsync(roomId, messageId, limit, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    private async Task<RoomHistoryPage> TakeHistoryAsync(Guid roomId, RoomHistoryPage page, CancellationToken ct)
    {
        _roomSync.NoteHistory(roomId, page.Messages);
        return page with { Messages = await this.NamedAsync(Task.FromResult(page.Messages), ct).ConfigureAwait(false) };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(Guid peerMemberId, CancellationToken ct = default)
        => _roomManagement.LoadMutualGroupsAsync(peerMemberId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<RoomBoardEntryItem>> LoadRoomBoardItemsAsync(
        Guid roomId,
        CancellationToken ct = default)
        => _roomManagement.LoadRoomBoardItemsAsync(roomId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, RoomBoardEntryItem? Item)> UpsertRoomBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default)
        => _roomManagement.UpsertRoomBoardItemAsync(itemId, roomId, kind, title, content, dueAtUtc, isPinned, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomBoardItemAsync(Guid roomId, Guid itemId, CancellationToken ct = default)
        => _roomManagement.DeleteRoomBoardItemAsync(roomId, itemId, ct);

    /// <inheritdoc />
    public Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
        => _roomManagement.SendAttachmentMessageAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, ct);

    /// <inheritdoc />
    public Task<ChatMessageItem> RepeatAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
        => _roomManagement.RepeatAttachmentMessageAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, ct);

    /// <inheritdoc />
    public Task<ChatMessageItem> ForwardAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        ChatAttachmentPreview attachment,
        string captionBody,
        CancellationToken ct = default)
        => _roomManagement.ForwardAttachmentMessageAsync(roomId, clientMessageId, attachment, captionBody, ct);

    /// <inheritdoc />
    public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _roomManagement.DownloadObjectBytesAsync(objectId, ct);

    /// <inheritdoc />
    public bool IsObjectCachedLocally(Guid objectId) => _roomManagement.IsObjectCachedLocally(objectId);

    /// <inheritdoc />
    public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _roomManagement.TryReadCachedObjectBytesAsync(objectId, ct);
}
