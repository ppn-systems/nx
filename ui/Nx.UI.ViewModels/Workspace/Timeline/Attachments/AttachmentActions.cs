// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Timeline.Attachments;

/// <summary>
/// Saves, reveals and opens attachments; does nothing in a room that blocks sharing. A file is written only from the
/// real bytes of the attachment, and every failure is told through the notice.
/// </summary>
internal sealed class AttachmentActions(
    IWorkspaceSession session,
    RoomSideSets cache,
    ActiveRoomViewModel room,
    IFilePickerService filePicker,
    IVideoPlaybackService? videoPlayback,
    LocalizationService loc,
    ActionNotice notice,
    Func<Guid, bool> hasEnded)
{
    /// <summary>The dialogs and folders attachments are saved through.</summary>
    public IFilePickerService FilePicker => filePicker;

    /// <summary>True where there is a file manager to show a saved file in.</summary>
    public bool CanShowInFolder => !filePicker.IsHandheld;

    /// <summary>True on a phone while the room blocks sharing: nothing of it goes to another app.</summary>
    public bool IsHandoffBlocked(Guid roomId) => filePicker.IsHandheld && room.IsRoomSharingBlocked(roomId);

    /// <summary>True for the file of an ended message: nothing of it is opened or saved any more.</summary>
    public bool HasEnded(Guid objectId) => hasEnded(objectId);

    /// <summary>Opens videos in the OS player; <see langword="null"/> where the platform cannot.</summary>
    public IVideoPlaybackService? VideoPlayback => videoPlayback;

    private bool IsBlocked => room.IsRoomSharingBlocked(room.ActiveRoomId);

    /// <summary>
    /// Downloads an object and lets the member choose where to save it. <paramref name="batchRoomId"/> is the room a bulk
    /// download started in: its block is the one that counts for every item, and the batch says what was saved.
    /// </summary>
    public async Task<AttachmentDownloadOutcome> DownloadObjectAsync(Guid objectId, string fileName, long sizeBytes, Guid? batchRoomId = null)
    {
        Guid roomId = batchRoomId ?? room.ActiveRoomId;
        if (objectId == Guid.Empty || IsWithheld() || hasEnded(objectId))
        {
            return AttachmentDownloadOutcome.NotSaved;
        }

        notice.Show(string.Empty);
        byte[]? bytes = await this.PayloadAsync(objectId, null, sizeBytes).ConfigureAwait(true);
        if (bytes is null)
        {
            return AttachmentDownloadOutcome.Failed;
        }

        if (IsWithheld() || hasEnded(objectId))
        {
            return AttachmentDownloadOutcome.NotSaved;
        }

        // A cancelled dialog is not a failure.
        (bool Saved, bool Done)? written = await this
            .TryWriteAsync(async () => (Saved: await filePicker.SaveFileAsync(fileName, bytes).ConfigureAwait(true), Done: true))
            .ConfigureAwait(true);
        if (written is not { } result)
        {
            return AttachmentDownloadOutcome.Failed;
        }

        if (!result.Saved)
        {
            return AttachmentDownloadOutcome.NotSaved;
        }

        if (batchRoomId is null)
        {
            this.TellSaved(1);
        }

        return AttachmentDownloadOutcome.Saved;

        bool IsWithheld() => room.IsRoomSharingBlocked(roomId) || (batchRoomId is null && this.IsBlocked);
    }

    /// <summary>On a phone nothing else shows that a save worked, so it is said; the desktop says nothing.</summary>
    public void TellSaved(int count)
    {
        if (filePicker.IsHandheld && count > 0)
        {
            notice.Show(count == 1 ? loc.AttachmentSavedNotice : loc.Format(nameof(LocalizationService.AttachmentBulkSavedFormat), count));
        }
    }

    /// <summary>Saves a message attachment where the member chooses and returns the path.</summary>
    public async Task<string?> SaveAsync(Guid messageId, Guid objectId, string fileName, byte[]? inlineBytes, long sizeBytes)
    {
        Guid roomId = room.ActiveRoomId;
        if (this.IsBlocked)
        {
            return null;
        }

        notice.Show(string.Empty);
        byte[]? bytes = await this.PayloadAsync(objectId, inlineBytes, sizeBytes).ConfigureAwait(true);
        if (bytes is null || this.IsBlockedNow(roomId) || hasEnded(objectId))
        {
            return null;
        }

        (string? Path, bool Done)? saved = await this
            .TryWriteAsync(async () => (Path: await filePicker.SaveFileWithPathAsync(fileName, bytes).ConfigureAwait(true), Done: true))
            .ConfigureAwait(true);

        // Empty: saved where the platform gives no local path, so there is nothing to remember.
        string? savedPath = saved?.Path;
        if (string.IsNullOrWhiteSpace(savedPath))
        {
            if (savedPath is not null)
            {
                this.TellSaved(1);
            }

            return null;
        }

        this.Remember(messageId, savedPath);
        return savedPath;
    }

    /// <summary>
    /// Saves to the downloads folder (unless already saved), reveals the file and returns the path. A phone has no folder
    /// to show: the file is saved to the device.
    /// </summary>
    public async Task<string?> RevealAsync(Guid messageId, Guid objectId, string fileName, byte[]? inlineBytes, long sizeBytes, string? existingPath)
    {
        if (filePicker.IsHandheld)
        {
            return await this.SaveAsync(messageId, objectId, fileName, inlineBytes, sizeBytes).ConfigureAwait(true);
        }

        string? path = await this.LocalCopyAsync(messageId, objectId, fileName, inlineBytes, sizeBytes, existingPath).ConfigureAwait(true);
        if (path is not null && !await this.TryLaunchAsync(() => filePicker.RevealInFileManagerAsync(path)).ConfigureAwait(true))
        {
            notice.Show(loc.AttachmentRevealFailedNotice);
        }

        return path;
    }

    /// <summary>
    /// Saves to the downloads folder (unless already saved), opens the file and returns the path. A phone opens a copy in
    /// the account's copies folder instead, and there is no path to remember.
    /// </summary>
    public async Task<string?> OpenAsync(Guid messageId, Guid objectId, string fileName, byte[]? inlineBytes, long sizeBytes, string? existingPath)
    {
        if (filePicker.IsHandheld)
        {
            await this.OpenOnPhoneAsync(objectId, fileName, inlineBytes, sizeBytes).ConfigureAwait(true);
            return null;
        }

        string? path = await this.LocalCopyAsync(messageId, objectId, fileName, inlineBytes, sizeBytes, existingPath).ConfigureAwait(true);
        if (path is not null && !await this.TryLaunchAsync(() => filePicker.OpenInDefaultAppAsync(path)).ConfigureAwait(true))
        {
            notice.Show(loc.AttachmentOpenFailedNotice);
        }

        return path;
    }

    private async Task OpenOnPhoneAsync(Guid objectId, string fileName, byte[]? inlineBytes, long sizeBytes)
    {
        Guid roomId = room.ActiveRoomId;
        if (this.IsBlocked || hasEnded(objectId))
        {
            return;
        }

        notice.Show(string.Empty);
        if (!filePicker.MayOpen(fileName))
        {
            notice.Show(loc.AttachmentNeverOpenedNotice);
            return;
        }

        byte[]? bytes = await this.PayloadAsync(objectId, inlineBytes, sizeBytes).ConfigureAwait(true);
        if (bytes is null || this.IsBlockedNow(roomId) || hasEnded(objectId))
        {
            return;
        }

        if (videoPlayback is null || !await this.TryLaunchAsync(() => videoPlayback.OpenAsync(objectId, fileName, bytes)).ConfigureAwait(true))
        {
            notice.Show(loc.AttachmentOpenFailedNotice);
        }
    }

    /// <summary>The remembered file while it is still whole, otherwise a new download; null when there is none.</summary>
    private async Task<string?> LocalCopyAsync(Guid messageId, Guid objectId, string fileName, byte[]? inlineBytes, long sizeBytes, string? existingPath)
    {
        Guid roomId = room.ActiveRoomId;
        if (this.IsBlocked || hasEnded(objectId))
        {
            return null;
        }

        notice.Show(string.Empty);
        if (IsWholeCopy(existingPath, sizeBytes))
        {
            return existingPath;
        }

        byte[]? bytes = await this.PayloadAsync(objectId, inlineBytes, sizeBytes).ConfigureAwait(true);
        if (bytes is null || this.IsBlockedNow(roomId) || hasEnded(objectId))
        {
            return null;
        }

        string? path = await this.TryWriteAsync(() => filePicker.SaveToDownloadsAsync(fileName, bytes)).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            notice.Show(loc.AttachmentSaveFailedNotice);
            return null;
        }

        this.Remember(messageId, path);
        return path;
    }

    // A file of another size is not the attachment: gone, edited, or written by a build that saved the file name.
    private static bool IsWholeCopy(string? path, long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        FileInfo file = new(path);
        return file.Exists && file.Length == sizeBytes;
    }

    private bool IsBlockedNow(Guid roomId) => room.IsRoomSharingBlocked(roomId) || this.IsBlocked;

    private void Remember(Guid messageId, string savedPath)
    {
        cache.SetSavedAttachmentPath(messageId, savedPath);
        _ = session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
    }

    private async Task<byte[]?> PayloadAsync(Guid objectId, byte[]? inlineBytes, long sizeBytes)
    {
        string failure = loc.AttachmentUnavailableNotice;
        if (objectId != Guid.Empty)
        {
            (byte[]? bytes, failure) = await AttachmentFetch
                .RunAsync(() => session.Objects.DownloadObjectBytesAsync(objectId), sizeBytes, session, loc)
                .ConfigureAwait(true);
            if (bytes is not null)
            {
                return bytes;
            }
        }

        if (inlineBytes is { Length: > 0 })
        {
            return inlineBytes;
        }

        notice.Show(failure);
        return null;
    }

    // Null when the write failed, after saying so.
    private async Task<T?> TryWriteAsync<T>(Func<Task<T>> write)
    {
        try
        {
            return await write().ConfigureAwait(true);
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            SessionCallGuard.Record(ex);
            notice.Show(loc.AttachmentSaveFailedNotice);
            return default;
        }
    }

    private async Task<bool> TryLaunchAsync(Func<Task<bool>> launch)
    {
        try
        {
            return await launch().ConfigureAwait(true);
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            SessionCallGuard.Record(ex);
            return false;
        }
    }
}
