// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    [RelayCommand]
    private async Task HeaderEditOrProfileAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        if (this.IsOmnichannelRoom)
        {
            this.BeginEditCustomerInfo();
            return;
        }

        if (!this.IsGroupOrChannel && room.PeerMemberId != Guid.Empty)
        {
            await this.OpenMemberProfileCoreAsync(room.PeerMemberId).ConfigureAwait(true);
            return;
        }

        if (!this.CanEditActiveRoomInfo)
        {
            return;
        }

        this.EditRoomProfileModal.Open(room, this.ActiveRoomAvatarBytes, this.ActiveRoomInitials, this.ActiveRoomColorIndex);
    }

    private void ApplyRoomMuteChanged(ConversationRoomItem updated)
    {
        _cache.UpdateRoom(updated);
        this.IsActiveRoomMuted = updated.IsMuted;
        this.RefreshConversationList();
    }

    private void ApplyRoomProfileSaved(ConversationRoomItem updated, byte[]? avatarBytes)
    {
        _cache.UpdateRoom(updated);
        this.ActiveRoomTitle = updated.Title;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(updated.Title);
        this.ActiveRoomAvatarBytes = avatarBytes;
        this.RefreshConversationList();
    }

    [RelayCommand]
    private Task CreateGroupWithPeerAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        Guid? peer = room is not null && room.PeerMemberId != Guid.Empty ? room.PeerMemberId : null;
        return this.CreateGroupModal.OpenWithPreselectedAsync(peer, CancellationToken.None);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendImageAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        IReadOnlyList<PickedMediaFile> files = await _filePickerService.PickImagesAsync(ct).ConfigureAwait(true);
        if (files.Count == 0)
        {
            PickedMediaFile? single = await _filePickerService.PickImageAsync(ct).ConfigureAwait(true);
            if (single is not null)
            {
                this.StagePickedFile(single, isImage: true);
            }

            return;
        }

        for (int i = 0; i < files.Count; i++)
        {
            this.StagePickedFile(files[i], isImage: true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFileAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        IReadOnlyList<PickedMediaFile> files = await _filePickerService.PickAttachmentFilesAsync(ct).ConfigureAwait(true);
        if (files.Count == 0)
        {
            PickedMediaFile? single = await _filePickerService.PickAttachmentFileAsync(ct).ConfigureAwait(true);
            if (single is not null)
            {
                this.StagePickedFile(single, isImage: false);
            }

            return;
        }

        for (int i = 0; i < files.Count; i++)
        {
            this.StagePickedFile(files[i], isImage: false);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFolderAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        PickedMediaFile? zip = await _filePickerService.PickFolderAsZipAsync(ct).ConfigureAwait(true);
        if (zip is not null)
        {
            this.StagePickedFile(zip, isImage: false);
        }
    }

    private void StagePickedFile(PickedMediaFile file, bool isImage)
    {
        ChatAttachmentPreview preview = ChatAttachmentPreview.Create(
            Guid.Empty,
            file.FileName,
            file.ContentType,
            file.Data.LongLength,
            isImage ? file.Data : null,
            file.ImageWidth,
            file.ImageHeight);
        this.PendingAttachments.Add(new PendingAttachmentItemViewModel(preview, file, this.RemovePendingAttachment));
        this.NotifyPendingAttachmentsChanged();
    }

    private async Task TogglePinMessageCoreAsync(Guid messageId, bool isPinned)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        OpStatus status = await _session.SetMessagePinnedAsync(room.RoomId, messageId, isPinned).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

        if (_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) && messages is not null)
        {
            string? pinnedBody = null;
            for (int i = 0; i < messages.Count; i++)
            {
                if (messages[i].MessageId == messageId)
                {
                    messages[i] = messages[i] with { IsPinned = isPinned };
                    pinnedBody = messages[i].Body;
                    break;
                }
            }

            if (isPinned && pinnedBody is not null)
            {
                this.HasPinnedBanner = true;
                this.PinnedBannerMessageId = messageId;
                this.PinnedBannerText = pinnedBody;
                _cache.UpdateRoom(room with { PinnedMessageId = messageId, PinnedMessagePreview = pinnedBody });
            }
            else if (!isPinned && this.PinnedBannerMessageId == messageId)
            {
                this.HasPinnedBanner = false;
                this.PinnedBannerMessageId = Guid.Empty;
                this.PinnedBannerText = string.Empty;
                _cache.UpdateRoom(room with { PinnedMessageId = null, PinnedMessagePreview = null });
            }

            this.RebuildTimeline(room);
        }
    }

    private async Task DownloadAttachmentAsync(Guid objectId, string fileName)
    {
        if (objectId == Guid.Empty)
        {
            return;
        }

        byte[]? bytes = await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
        if (bytes is null)
        {
            return;
        }

        _ = await _filePickerService.SaveFileAsync(fileName, bytes).ConfigureAwait(true);
    }

    private async Task<byte[]?> ResolveAttachmentPayloadBytesAsync(
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes)
    {
        if (objectId != Guid.Empty)
        {
            byte[]? downloaded = await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
            if (downloaded is { Length: > 0 })
            {
                return downloaded;
            }
        }

        if (fallbackInlineBytes is { Length: > 0 })
        {
            return fallbackInlineBytes;
        }

        return System.Text.Encoding.UTF8.GetBytes(fileName);
    }

    private async Task<string?> DownloadMessageAttachmentAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes)
    {
        byte[]? bytes = await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true);
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService.SaveFileWithPathAsync(fileName, bytes).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            _cache.SetSavedAttachmentPath(messageId, savedPath);
            _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
        }

        return savedPath;
    }

    private async Task<string?> OpenAttachmentFolderAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes,
        string? existingLocalPath)
    {
        byte[]? bytes = string.IsNullOrWhiteSpace(existingLocalPath)
            ? await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true)
            : [];
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService
            .SaveToDownloadsAndRevealAsync(fileName, bytes, existingLocalPath)
            .ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            _cache.SetSavedAttachmentPath(messageId, savedPath);
            _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
        }

        return savedPath;
    }

    private HashSet<Guid> GetAdminSenderIdSet()
    {
        HashSet<Guid> admins = [];
        for (int i = 0; i < _cache.ActiveMembers.Count; i++)
        {
            if (_cache.ActiveMembers[i].Role is RoomMemberRole.Owner or RoomMemberRole.Moderator)
            {
                _ = admins.Add(_cache.ActiveMembers[i].MemberId);
            }
        }

        return admins;
    }
}
