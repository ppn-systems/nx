// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>"Merge customers" flow of the omnichannel details pane.</summary>
    public OmnichannelMergeViewModel OmnichannelMerge => field ??= new(_session, _loc, this, () => _channelPermissions.CanHandle, () => _cache.Rooms);
    /// <summary>Phone lookup and friend request modal of the omnichannel conversation drawer.</summary>
    public ChannelFriendRequestModalViewModel ChannelFriendRequestModal => _friendRequestModal ??= new(_session, _loc, _time, this, () => _channelPermissions);
    private ChannelFriendRequestModalViewModel? _friendRequestModal;
    /// <summary>Edit and recall dialogs of the message menu.</summary>
    public MessageActionsViewModel MessageActions => field ??= new MessageActionsViewModel(_session, _session, _loc, () => this.ActiveRoomId, id => _cache.FindRoom(id) is { ExternalChannel: not null });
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

        if (this.CanEditActiveRoomInfo)
        {
            this.EditRoomProfileModal.Open(room, this.ActiveRoomAvatarBytes, this.ActiveRoomInitials, this.ActiveRoomColorIndex);
        }
    }

    private void ApplyRoomMuteChanged(ConversationRoomItem updated)
    {
        _cache.UpdateRoom(updated);
        this.OnRoomMuteStateChanged();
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
        Guid? peer = _cache.FindRoom(this.ActiveRoomId) is { PeerMemberId: Guid peerId } && peerId != Guid.Empty ? peerId : null;
        return this.CreateGroupModal.OpenWithPreselectedAsync(peer, CancellationToken.None);
    }

    private int _pickerOpen;
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendImageAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        await this.PickAndStageAsync(_filePickerService.PickImagesAsync, isImage: true, ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFileAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        await this.PickAndStageAsync(_filePickerService.PickAttachmentFilesAsync, isImage: false, ct).ConfigureAwait(true);
    }

    private async Task PickAndStageAsync(
        Func<CancellationToken, Task<IReadOnlyList<PickedMediaFile>>> pick,
        bool isImage,
        CancellationToken ct)
    {
        // AsyncRelayCommand only guards Execute/CanExecute, not a direct ExecuteAsync: allow one OS picker at a time.
        if (Interlocked.Exchange(ref _pickerOpen, 1) != 0)
        {
            return;
        }

        try
        {
            IReadOnlyList<PickedMediaFile> files = await pick(ct).ConfigureAwait(true);
            for (int i = 0; i < files.Count; i++)
            {
                this.StagePickedFile(files[i], isImage);
            }
        }
        finally
        {
            Volatile.Write(ref _pickerOpen, 0);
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
        ChannelKind? channel = _cache.FindRoom(this.ActiveRoomId)?.ExternalChannel;
        if (this.IsOmnichannelRoom && ComposerAttachmentPolicy.RefusalKey(channel, this.IsInternalNoteMode, file) is string refusal)
        {
            this.OmnichannelErrorText = _loc.Get(refusal);
            return;
        }

        this.PendingAttachments.Add(new PendingAttachmentItemViewModel(ComposerAttachmentPolicy.CreatePreview(file, isImage), file, this.RemovePendingAttachment));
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
                    pinnedBody = MessageBodyDisplay.Resolve(messages[i].Body, room.ExternalChannel, _loc);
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
        if (objectId == Guid.Empty || this.IsRoomSharingBlocked(this.ActiveRoomId))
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
        if (this.IsRoomSharingBlocked(this.ActiveRoomId))
        {
            return null;
        }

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
        if (this.IsRoomSharingBlocked(this.ActiveRoomId))
        {
            return null;
        }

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

    private async Task<string?> OpenAttachmentAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes,
        string? existingLocalPath)
    {
        if (this.IsRoomSharingBlocked(this.ActiveRoomId))
        {
            return null;
        }

        byte[]? bytes = string.IsNullOrWhiteSpace(existingLocalPath)
            ? await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true)
            : [];
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService
            .SaveToDownloadsAsync(fileName, bytes, existingLocalPath)
            .ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(savedPath))
        {
            return null;
        }

        _ = await _filePickerService.OpenInDefaultAppAsync(savedPath).ConfigureAwait(true);
        _cache.SetSavedAttachmentPath(messageId, savedPath);
        _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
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
    /// <summary>Audited read-only oversee entry (inert unless the account holds the permission).</summary>
    public OverseeViewModel Oversee => field ??= new(_session, _loc, this.ApplyOverseeRooms, id => this.SelectRoomAsync(id));
}
