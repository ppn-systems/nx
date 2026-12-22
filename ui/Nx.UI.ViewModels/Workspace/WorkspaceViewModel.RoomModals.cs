// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    [RelayCommand]
    private async Task HeaderEditOrProfileAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        if (this.Room.IsOmnichannelRoom)
        {
            this.CustomerInfo.BeginEditCustomerInfo();
            return;
        }

        if (!this.Room.IsGroupOrChannel && room.PeerMemberId != Guid.Empty)
        {
            await this.Room.OpenMemberProfileAsync(room.PeerMemberId).ConfigureAwait(true);
            return;
        }

        if (this.Room.CanEditActiveRoomInfo)
        {
            this.Room.EditRoomProfileModal.Open(room, this.Room.ActiveRoomAvatarBytes, this.Room.ActiveRoomInitials, this.Room.ActiveRoomColorIndex);
        }
    }

    [RelayCommand]
    private Task CreateGroupWithPeerAsync()
    {
        Guid? peer = _cache.FindRoom(this.Room.ActiveRoomId) is { PeerMemberId: Guid peerId } && peerId != Guid.Empty ? peerId : null;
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
        ChannelKind? channel = _cache.FindRoom(this.Room.ActiveRoomId)?.ExternalChannel;
        if (this.Room.IsOmnichannelRoom && ComposerAttachmentPolicy.RefusalKey(channel, this.IsInternalNoteMode, file) is string refusal)
        {
            this.CustomerInfo.OmnichannelErrorText = _loc.Get(refusal);
            return;
        }

        this.PendingAttachments.Add(new PendingAttachmentItemViewModel(ComposerAttachmentPolicy.CreatePreview(file, isImage), file, this.RemovePendingAttachment));
        this.NotifyPendingAttachmentsChanged();
    }

    /// <summary>Audited read-only oversee entry (inert unless the account holds the permission).</summary>
    public OverseeViewModel Oversee => field ??= new(_session, _loc, this.ApplyOverseeRooms, id => this.SelectRoomAsync(id));
}
