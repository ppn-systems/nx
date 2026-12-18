// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Storage;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public async Task<(OpStatus Status, MemberProfileModel? Profile)> GetMemberProfileAsync(
        Guid? targetMemberId = null,
        CancellationToken ct = default)
    {
        (OpStatus status, MemberProfileSnapshot? snapshot) = await _socket
            .GetMemberProfileAsync(targetMemberId ?? Guid.Empty, ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || snapshot is null)
        {
            return (status, null);
        }

        (byte[]? avatarBytes, byte[]? coverBytes) = await _objectTransfer
            .DownloadProfileMediaAsync(snapshot.AvatarObjectId, snapshot.CoverObjectId, ct)
            .ConfigureAwait(false);

        return (OpStatus.Ok, WorkspaceModelMapper.MapProfile(snapshot, avatarBytes, coverBytes));
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, MemberProfileModel? Profile)> UpdateOwnProfileAsync(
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
    {
        (OpStatus status, MemberProfileSnapshot? snapshot) = await _socket
            .UpdateOwnProfileAsync(
                displayName,
                bioDescription,
                gender,
                birthDay,
                birthMonth,
                birthYear,
                phoneNumber,
                avatarObjectId,
                coverObjectId,
                ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || snapshot is null)
        {
            return (status, null);
        }

        this.Account = this.Account with { DisplayName = snapshot.DisplayName };
        (byte[]? avatarBytes, byte[]? coverBytes) = await _objectTransfer
            .DownloadProfileMediaAsync(snapshot.AvatarObjectId, snapshot.CoverObjectId, ct)
            .ConfigureAwait(false);

        return (OpStatus.Ok, WorkspaceModelMapper.MapProfile(snapshot, avatarBytes, coverBytes));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadProfileImageAsync(
        StorageObjectPurpose purpose,
        PickedMediaFile file,
        CancellationToken ct = default)
        => _objectTransfer.UploadAndCommitAsync(purpose, Guid.Empty, file, ct);

    /// <inheritdoc />
    public Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        Guid[] raw = memberIds.Count == 0 ? [] : [.. memberIds];
        return _socket.AddRoomMembersAsync(roomId, raw, ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> RemoveRoomMemberAsync(Guid roomId, Guid targetMemberId, CancellationToken ct = default)
        => _socket.RemoveRoomMemberAsync(roomId, targetMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomMemberRoleAsync(
        Guid roomId,
        Guid targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
        => _socket.SetRoomMemberRoleAsync(roomId, targetMemberId, role, ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic,
        Guid avatarObjectId,
        CancellationToken ct = default)
        => _socket.UpdateRoomProfileAsync(roomId, name, topic, avatarObjectId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadRoomAvatarAsync(
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default)
        => _objectTransfer.UploadAndCommitAsync(StorageObjectPurpose.RoomAvatar, roomId, file, ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
        => _socket.UpdateRoomManagementAsync(
            roomId,
            memberPermissions,
            highlightAdminMessages,
            allowNewMemberHistory,
            disappearingSeconds,
            ct);

    /// <inheritdoc />
    public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
        => _socket.LeaveRoomAsync(roomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default)
        => _socket.DeleteRoomAsync(roomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
        => _socket.SetRoomPreferenceAsync(roomId, isPinned, mutedUntilUnixMs, isHidden, ct);

    /// <inheritdoc />
    public Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
        => _socket.ClearRoomHistoryAsync(roomId, upToRoomSeq, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default)
        => _socket.SetMessagePinnedAsync(roomId, messageId, isPinned, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChatMessageItem>> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid? senderMemberId = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<ChatMessageSnapshot> snapshots) = await _socket
            .SearchRoomMessagesAsync(
                roomId,
                query,
                senderMemberId ?? Guid.Empty,
                fromUtc?.ToUnixTimeMilliseconds() ?? 0L,
                toUtc?.ToUnixTimeMilliseconds() ?? 0L,
                limit: 50,
                ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || snapshots.Count == 0)
        {
            return [];
        }

        List<ChatMessageItem> items = new(snapshots.Count);
        for (int i = 0; i < snapshots.Count; i++)
        {
            items.Add(WorkspaceModelMapper.MapMessage(
                snapshots[i],
                this.Account.MemberId,
                this.Account.DisplayName,
                _loc));
        }

        return items;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(
        Guid peerMemberId,
        CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<ChatRoomSummarySnapshot> rooms) = await _socket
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
            items.Add(WorkspaceModelMapper.MapRoomSummary(rooms[i], _loc, nowUtc));
        }

        return items;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomBoardEntryItem>> LoadRoomBoardItemsAsync(
        Guid roomId,
        CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<RoomBoardItemSnapshot> items) = await _socket
            .ListRoomBoardItemsAsync(roomId, ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || items.Count == 0)
        {
            return [];
        }

        List<RoomBoardEntryItem> result = new(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            result.Add(WorkspaceModelMapper.MapBoardItem(items[i]));
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, RoomBoardEntryItem? Item)> UpsertRoomBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default)
    {
        (OpStatus status, RoomBoardItemSnapshot? snapshot) = await _socket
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

        return (status, snapshot is null ? null : WorkspaceModelMapper.MapBoardItem(snapshot));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomBoardItemAsync(Guid roomId, Guid itemId, CancellationToken ct = default)
        => _socket.DeleteRoomBoardItemAsync(roomId, itemId, ct);

    /// <inheritdoc />
    public async Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        (OpStatus uploadStatus, Guid objectId) = await _objectTransfer
            .UploadAndCommitAsync(StorageObjectPurpose.ChatAttachment, roomId, file, ct)
            .ConfigureAwait(false);

        if (uploadStatus != OpStatus.Ok || objectId == Guid.Empty)
        {
            throw new InvalidOperationException("Failed to upload attachment.");
        }

        string effectiveBody = string.IsNullOrWhiteSpace(captionBody) ? file.FileName : captionBody.Trim();
        SendMessageOutcome ack = await _socket.SendMessageAsync(
            roomId,
            clientMessageId,
            effectiveBody,
            quoteReply?.TargetMessageId,
            mentionIds: null,
            mentionAll: false,
            attachmentObjectId: objectId,
            ct: ct).ConfigureAwait(false);

        bool isImage = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        return new ChatMessageItem
        {
            MessageId = ack.MessageId == Guid.Empty ? clientMessageId : ack.MessageId,
            RoomId = roomId,
            RoomSeq = ack.RoomSeq,
            ClientMessageId = clientMessageId,
            SenderId = this.Account.MemberId,
            SenderName = this.Account.DisplayName,
            SenderColorIndex = AvatarPalette.FromId(this.Account.MemberId),
            IsMine = true,
            Body = effectiveBody,
            QuoteReply = quoteReply,
            Attachment = ChatAttachmentPreview.Create(
                objectId,
                file.FileName,
                file.ContentType,
                file.Data.LongLength,
                isImage ? file.Data : null,
                file.ImageWidth,
                file.ImageHeight),
            DeliveryState = ack.IsOk ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = ack.CreatedAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(ack.CreatedAtUnixMs)
                : _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.DownloadBytesAsync(objectId, ct);

    /// <inheritdoc />
    public bool IsObjectCachedLocally(Guid objectId) => _objectTransfer.IsCached(objectId);

    /// <inheritdoc />
    public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.TryReadCachedAsync(objectId, ct);
}
