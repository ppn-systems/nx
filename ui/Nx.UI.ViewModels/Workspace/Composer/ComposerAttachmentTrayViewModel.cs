// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The attachments waiting to be sent, kept per room: picking files and folders, pasting, screen captures, and the
/// refusals of a customer channel. An add that ends late lands in the room in which it began.
/// </summary>
public sealed partial class ComposerAttachmentTrayViewModel : ObservableObject
{
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly WorkspacePreferenceState _preferences;
    private readonly RoomDraftStore _draftStore;
    private readonly IOmnichannelActions _omnichannel;
    private readonly IFilePickerService _filePickerService;
    private readonly Func<Task<IReadOnlyList<PickedMediaFile>>>? _clipboardMediaProvider;
    private readonly Func<bool, Task>? _captureScreenRequested;
    private readonly Func<bool> _isComposerVisible;
    private readonly Func<ComposerMode> _openRoomMode;

    private Guid _trayRoomId;
    private ConversationRoomItem? _trayRoom;
    private int _pickerOpen;
    private bool _closed;

    internal ComposerAttachmentTrayViewModel(
        RoomStateCache cache,
        LocalizationService loc,
        WorkspacePreferenceState preferences,
        RoomDraftStore draftStore,
        IOmnichannelActions omnichannel,
        IFilePickerService filePickerService,
        Func<Task<IReadOnlyList<PickedMediaFile>>>? clipboardMediaProvider,
        Func<bool, Task>? captureScreenRequested,
        Func<bool> isComposerVisible,
        Func<ComposerMode> openRoomMode)
    {
        _cache = cache;
        _loc = loc;
        _preferences = preferences;
        _draftStore = draftStore;
        _omnichannel = omnichannel;
        _filePickerService = filePickerService;
        _clipboardMediaProvider = clipboardMediaProvider;
        _captureScreenRequested = captureScreenRequested;
        _isComposerVisible = isComposerVisible;
        _openRoomMode = openRoomMode;
    }

    private readonly record struct AttachmentOrigin(Guid RoomId, ConversationRoomItem? Room, int ForgetCount);

    /// <summary>Raised after the files of the open room changed.</summary>
    internal event Action? Changed;

    /// <summary>Queued images or files staged in the composer tray.</summary>
    public ObservableRangeList<PendingAttachmentItemViewModel> PendingAttachments { get; } = [];

    /// <summary>True when at least one attachment is queued for sending.</summary>
    public bool HasPendingAttachment => this.PendingAttachments.Count > 0;

    /// <summary>Formatted header label describing the queued attachments (e.g. <c>1 photo</c>).</summary>
    public string PendingAttachmentsHeaderText
    {
        get
        {
            if (this.PendingAttachments.Count == 0)
            {
                return string.Empty;
            }

            bool allImages = true;
            for (int i = 0; i < this.PendingAttachments.Count; i++)
            {
                if (!this.PendingAttachments[i].IsImage)
                {
                    allImages = false;
                    break;
                }
            }

            return allImages
                ? _loc.Format("ComposerPendingPhotosCountFormat", this.PendingAttachments.Count)
                : _loc.Format("ComposerPendingFilesCountFormat", this.PendingAttachments.Count);
        }
    }

    /// <summary>Preferred screenshot mode (<see langword="true"/> = include Nx window, <see langword="false"/> = clean).</summary>
    [ObservableProperty]
    public partial bool PreferScreenshotWithWindow { get; set; } = true;

    /// <summary>
    /// Call before a screen capture starts. The returned action attaches the capture to the room that is open now,
    /// whatever is open when it ends, and returns <see langword="false"/> when nothing was attached.
    /// </summary>
    public Func<ChatAttachmentPreview, PickedMediaFile?, bool> PrepareScreenshotAttachment()
    {
        AttachmentOrigin origin = _isComposerVisible() ? this.OpenRoomOrigin() : default;
        return (preview, file) => this.AttachScreenshot(origin, preview, file);
    }

    /// <summary>Attempts to paste clipboard images or files into the pending attachments tray.</summary>
    public async Task<bool> TryPasteMediaFromClipboardAsync()
    {
        if (!_isComposerVisible() || _clipboardMediaProvider is null)
        {
            return false;
        }

        AttachmentOrigin origin = this.OpenRoomOrigin();
        IReadOnlyList<PickedMediaFile> media = await _clipboardMediaProvider().ConfigureAwait(true);
        if (media.Count == 0)
        {
            return false;
        }

        this.StartAdding(origin);

        for (int i = 0; i < media.Count; i++)
        {
            PickedMediaFile file = media[i];
            bool isImage = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            this.StagePickedFile(origin, file, isImage);
        }

        return true;
    }

    // The tray holds the open room's files; the others wait in the draft store until their room is opened again.
    internal void ShowRoom(Guid roomId)
    {
        if (roomId == _trayRoomId)
        {
            _trayRoom = _cache.FindRoom(roomId) ?? _trayRoom;
            return;
        }

        if (_preferences.Current.AutoRestoreDrafts)
        {
            foreach (PendingAttachmentItemViewModel item in this.PendingAttachments)
            {
                _draftStore.AddAttachment(_trayRoomId, item);
            }
        }

        _trayRoomId = roomId;
        _trayRoom = _cache.FindRoom(roomId);
        this.PendingAttachments.ReplaceAll(_draftStore.TakeAttachments(roomId));
        this.NotifyChanged();
    }

    internal bool IsShowingRoom(Guid roomId) => roomId == _trayRoomId;

    // The member left or deleted the room shown. It may still be on screen, so the tray keeps pointing at it.
    internal void ForgetShownRoom()
    {
        _trayRoom = null;
        this.ClearPendingAttachment();
    }

    // Puts back files that were taken out to be sent and were not.
    internal void Restore(IReadOnlyList<PendingAttachmentItemViewModel> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            this.PendingAttachments.Add(items[i]);
        }

        this.NotifyChanged();
    }

    // Nothing is added after this, also by a picker that is still open.
    internal void Close()
    {
        _closed = true;
        this.PendingAttachments.Clear();
    }

    /// <summary>Removes all queued attachments from the composer.</summary>
    [RelayCommand]
    internal void ClearPendingAttachment()
    {
        this.PendingAttachments.Clear();
        this.NotifyChanged();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendImageAsync(CancellationToken ct)
    {
        if (!_isComposerVisible())
        {
            return;
        }

        await this.PickAndStageAsync(_filePickerService.PickImagesAsync, isImage: true, ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFileAsync(CancellationToken ct)
    {
        if (!_isComposerVisible())
        {
            return;
        }

        await this.PickAndStageAsync(_filePickerService.PickAttachmentFilesAsync, isImage: false, ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFolderAsync(CancellationToken ct)
    {
        if (!_isComposerVisible())
        {
            return;
        }

        AttachmentOrigin origin = this.OpenRoomOrigin();
        PickedMediaFile? zip = await _filePickerService.PickFolderAsZipAsync(ct).ConfigureAwait(true);
        if (zip is not null)
        {
            this.StartAdding(origin);
            this.StagePickedFile(origin, zip, isImage: false);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task CapturePreferredScreenAsync()
        => _captureScreenRequested is null ? Task.CompletedTask : _captureScreenRequested(this.PreferScreenshotWithWindow);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task SelectAndCaptureScreenAsync(bool includeWindow)
    {
        this.PreferScreenshotWithWindow = includeWindow;
        return _captureScreenRequested is null ? Task.CompletedTask : _captureScreenRequested(includeWindow);
    }

    private bool AttachScreenshot(AttachmentOrigin origin, ChatAttachmentPreview preview, PickedMediaFile? file)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if ((origin.RoomId == _trayRoomId && !_isComposerVisible())
            || this.FindAttachmentRoom(origin) is not { } room)
        {
            return false;
        }

        this.StartAdding(origin);
        if (file is not null && this.RefuseAttachment(room, file))
        {
            return false;
        }

        this.AddPendingAttachment(origin.RoomId, new PendingAttachmentItemViewModel(preview, file, this.RemovePendingAttachment));
        return true;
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
            AttachmentOrigin origin = this.OpenRoomOrigin();
            IReadOnlyList<PickedMediaFile> files = await pick(ct).ConfigureAwait(true);
            if (files.Count > 0)
            {
                this.StartAdding(origin);
            }

            for (int i = 0; i < files.Count; i++)
            {
                this.StagePickedFile(origin, files[i], isImage);
            }
        }
        finally
        {
            Volatile.Write(ref _pickerOpen, 0);
        }
    }

    // Once per add action, before its first file: a refusal within the action then stays, whatever the order.
    private void StartAdding(AttachmentOrigin origin)
        => _omnichannel.ClearError(OmnichannelAction.Attachment, origin.RoomId);

    private void StagePickedFile(AttachmentOrigin origin, PickedMediaFile file, bool isImage)
    {
        if (this.FindAttachmentRoom(origin) is not { } room || this.RefuseAttachment(room, file))
        {
            return;
        }

        this.AddPendingAttachment(origin.RoomId, new PendingAttachmentItemViewModel(ComposerAttachmentPolicy.CreatePreview(file, isImage), file, this.RemovePendingAttachment));
    }

    // Taken when the member starts to add a file: the room, and how to tell later that it was left meanwhile.
    private AttachmentOrigin OpenRoomOrigin()
        => new(_trayRoomId, _cache.FindRoom(_trayRoomId) ?? _trayRoom, _draftStore.ForgetCount(_trayRoomId));

    // Null when nothing may be added any more: the room was left or deleted, the workspace is closed, or the room
    // was switched away from while drafts are not kept. A room missing from a reloaded list keeps its rules.
    private ConversationRoomItem? FindAttachmentRoom(AttachmentOrigin origin)
        => _closed
            || _draftStore.ForgetCount(origin.RoomId) != origin.ForgetCount
            || (origin.RoomId != _trayRoomId && !_preferences.Current.AutoRestoreDrafts)
                ? null
                : _cache.FindRoom(origin.RoomId) ?? origin.Room;

    // The rules of the room the file goes to, which need not be the open one.
    private bool RefuseAttachment(ConversationRoomItem room, PickedMediaFile file)
    {
        if (room.Section != WorkspaceSection.Omnichannel)
        {
            return false;
        }

        ComposerMode mode = room.RoomId == _trayRoomId
            ? _openRoomMode()
            : (_draftStore.TryGet(room.RoomId, out RoomDraftState? draft) && draft is not null ? draft.Mode : ComposerMode.PublicReply);
        if (ComposerAttachmentPolicy.RefusalKey(room.ExternalChannel, mode == ComposerMode.InternalNote, file) is not string refusal)
        {
            return false;
        }

        _omnichannel.ShowError(OmnichannelAction.Attachment, room.RoomId, _loc.Get(refusal));
        return true;
    }

    private void AddPendingAttachment(Guid roomId, PendingAttachmentItemViewModel item)
    {
        if (roomId != _trayRoomId)
        {
            _draftStore.AddAttachment(roomId, item);
            return;
        }

        this.PendingAttachments.Add(item);
        this.NotifyChanged();
    }

    private void RemovePendingAttachment(Guid itemId)
    {
        for (int i = 0; i < this.PendingAttachments.Count; i++)
        {
            if (this.PendingAttachments[i].ItemId == itemId)
            {
                this.PendingAttachments.RemoveAt(i);
                this.NotifyChanged();
                break;
            }
        }
    }

    private void NotifyChanged()
    {
        this.OnPropertyChanged(nameof(this.HasPendingAttachment));
        this.OnPropertyChanged(nameof(this.PendingAttachmentsHeaderText));
        this.Changed?.Invoke();
    }
}
