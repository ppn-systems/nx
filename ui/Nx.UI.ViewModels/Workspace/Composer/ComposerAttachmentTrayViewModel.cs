// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The attachments waiting to be sent, kept per room: picking files and folders, pasting, dropping, screen captures,
/// and the refusals. An add that ends late lands in the room in which it began.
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
    private readonly TimeProvider _time;
    private readonly Func<bool> _isComposerVisible;
    private readonly Func<ComposerMode> _openRoomMode;

    private static readonly TimeSpan s_addOrderWait = TimeSpan.FromSeconds(5);

    private Task _lastAdd = Task.CompletedTask;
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
        Func<ComposerMode> openRoomMode,
        TimeProvider time)
    {
        _time = time;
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
                ? _loc.Format(nameof(LocalizationService.ComposerPendingPhotosCountFormat), this.PendingAttachments.Count)
                : _loc.Format(nameof(LocalizationService.ComposerPendingFilesCountFormat), this.PendingAttachments.Count);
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

    /// <summary>
    /// Attempts to paste clipboard images or files into the pending attachments tray of the room open now.
    /// </summary>
    /// <param name="isWanted">Asked before the media is read; <see langword="false"/> adds nothing.</param>
    public Task<bool> TryPasteMediaFromClipboardAsync(Func<Task<bool>>? isWanted = null)
        => _clipboardMediaProvider is null
            ? Task.FromResult(false)
            : this.TryAttachAsync(_clipboardMediaProvider, isWanted);

    /// <summary>
    /// Adds what <paramref name="read"/> yields to the room open now: a paste or a drop. They are added in the order
    /// they were asked for, and what is refused is said. A read that fails adds nothing.
    /// </summary>
    /// <param name="read">Reads the files; an <see cref="AttachmentBatch"/> also says what it refused.</param>
    /// <param name="isWanted">Asked before the files are read; <see langword="false"/> adds nothing.</param>
    /// <returns><see langword="true"/> when there was something to attach or to refuse.</returns>
    public async Task<bool> TryAttachAsync(Func<Task<IReadOnlyList<PickedMediaFile>>> read, Func<Task<bool>>? isWanted = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (!_isComposerVisible())
        {
            return false;
        }

        AttachmentOrigin origin = this.OpenRoomOrigin();
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (isWanted is not null && !await isWanted().ConfigureAwait(true))
            {
                return false;
            }

            // Only an add that reads files takes a place in the order: a text paste must not let a later one pass.
            Task previous = _lastAdd;
            _lastAdd = done.Task;

            IReadOnlyList<PickedMediaFile> media = await read().ConfigureAwait(true);

            // An earlier add that never answers must not hold back this one for ever.
            try
            {
                await previous.WaitAsync(s_addOrderWait, _time).ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                // The earlier one is stuck; this one goes on without it.
            }

            AttachmentRefusals refused = media is AttachmentBatch batch ? batch.Refusals : AttachmentRefusals.None;
            if (media.Count == 0 && refused == AttachmentRefusals.None)
            {
                return false;
            }

            this.StageFiles(origin, media, isImage: null, refused);
            return true;
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or ArgumentException
                                   or InvalidOperationException
                                   or NotSupportedException
                                   or TimeoutException
                                   or System.Runtime.InteropServices.ExternalException)
        {
            // A clipboard that cannot be opened: the text paste is the text box's and goes on.
            return false;
        }
        finally
        {
            done.SetResult();
        }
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
            this.StageFiles(origin, [zip], isImage: false);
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
        string? refusal = file is null ? null : this.RefusalKey(room, file);
        refusal ??= this.IsFull(origin.RoomId) ? nameof(LocalizationService.AttachmentAddLimit) : null;
        if (refusal is not null)
        {
            this.ShowRefusals(room, [refusal]);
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
            // The picker says nothing of what it left out: it is said here, as for a paste or a drop.
            AttachmentRefusals refused = files is AttachmentBatch batch ? batch.Refusals : AttachmentRefusals.None;
            if (files.Count > 0 || refused != AttachmentRefusals.None)
            {
                this.StageFiles(origin, files, isImage, refused);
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

    // Stages what may be staged; one text then covers everything that was refused. A null isImage goes by the type.
    private void StageFiles(AttachmentOrigin origin, IReadOnlyList<PickedMediaFile> files, bool? isImage, AttachmentRefusals refused = AttachmentRefusals.None)
    {
        this.StartAdding(origin);
        if (this.FindAttachmentRoom(origin) is not { } room)
        {
            return;
        }

        List<string> refusals = [];
        if (refused.HasFlag(AttachmentRefusals.TooLarge))
        {
            refusals.Add(room.Section == WorkspaceSection.Omnichannel ? nameof(LocalizationService.ComposerAttachmentTooLarge) : nameof(LocalizationService.AttachmentTooLarge));
        }

        if (refused.HasFlag(AttachmentRefusals.Folder))
        {
            refusals.Add(nameof(LocalizationService.AttachmentFolderNotSupported));
        }

        if (refused.HasFlag(AttachmentRefusals.Empty))
        {
            refusals.Add(nameof(LocalizationService.AttachmentEmpty));
        }

        if (refused.HasFlag(AttachmentRefusals.Unreadable))
        {
            refusals.Add(nameof(LocalizationService.AttachmentUnreadable));
        }

        if (refused.HasFlag(AttachmentRefusals.OverLimit))
        {
            refusals.Add(nameof(LocalizationService.AttachmentAddLimit));
        }

        for (int i = 0; i < files.Count; i++)
        {
            PickedMediaFile file = files[i];
            if (this.RefusalKey(room, file) is { } refusal)
            {
                if (!refusals.Contains(refusal))
                {
                    refusals.Add(refusal);
                }

                continue;
            }

            if (this.IsFull(origin.RoomId))
            {
                if (!refusals.Contains(nameof(LocalizationService.AttachmentAddLimit)))
                {
                    refusals.Add(nameof(LocalizationService.AttachmentAddLimit));
                }

                continue;
            }

            bool asImage = isImage ?? file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            this.AddPendingAttachment(origin.RoomId, new PendingAttachmentItemViewModel(ComposerAttachmentPolicy.CreatePreview(file, asImage), file, this.RemovePendingAttachment));
        }

        this.ShowRefusals(room, refusals);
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
    private string? RefusalKey(ConversationRoomItem room, PickedMediaFile file)
    {
        if (room.Section != WorkspaceSection.Omnichannel)
        {
            return null;
        }

        ComposerMode mode = room.RoomId == _trayRoomId
            ? _openRoomMode()
            : (_draftStore.TryGet(room.RoomId, out RoomDraftState? draft) && draft is not null ? draft.Mode : ComposerMode.PublicReply);
        return ComposerAttachmentPolicy.RefusalKey(room.ExternalChannel, mode == ComposerMode.InternalNote, file);
    }

    private void ShowRefusals(ConversationRoomItem room, List<string> keys)
    {
        if (keys.Count > 0)
        {
            _omnichannel.ShowError(OmnichannelAction.Attachment, room.RoomId, string.Join(' ', keys.ConvertAll(this.RefusalText)));
        }
    }

    // The limit text is the one with numbers to fill in.
    private string RefusalText(string key)
        => key == nameof(LocalizationService.AttachmentAddLimit) ? _loc.AttachmentAddLimit : _loc.Get(key);

    // Only what is added is held to this: files put back and files of a draft are kept, however many.
    private bool IsFull(Guid roomId)
        => (roomId == _trayRoomId ? this.PendingAttachments.Count : _draftStore.AttachmentCount(roomId)) >= AttachmentBatch.MaxFiles;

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
