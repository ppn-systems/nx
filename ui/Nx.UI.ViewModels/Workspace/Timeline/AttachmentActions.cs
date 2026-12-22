// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Saves, reveals and opens attachments; does nothing in a room that blocks sharing.</summary>
internal sealed class AttachmentActions(
    IWorkspaceSession session,
    RoomSideSets cache,
    ActiveRoomViewModel room,
    IFilePickerService filePicker,
    IVideoPlaybackService? videoPlayback)
{
    /// <summary>The dialogs and folders attachments are saved through.</summary>
    public IFilePickerService FilePicker => filePicker;

    /// <summary>Opens videos in the OS player; <see langword="null"/> where the platform cannot.</summary>
    public IVideoPlaybackService? VideoPlayback => videoPlayback;

    private bool IsBlocked => room.IsRoomSharingBlocked(room.ActiveRoomId);

    /// <summary>Downloads an object and lets the member choose where to save it.</summary>
    public async Task DownloadObjectAsync(Guid objectId, string fileName)
    {
        if (objectId == Guid.Empty || this.IsBlocked)
        {
            return;
        }

        byte[]? bytes = await session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
        if (bytes is null)
        {
            return;
        }

        _ = await filePicker.SaveFileAsync(fileName, bytes).ConfigureAwait(true);
    }

    /// <summary>Saves a message attachment where the member chooses and returns the path.</summary>
    public async Task<string?> SaveAsync(Guid messageId, Guid objectId, string fileName, byte[]? inlineBytes)
    {
        if (this.IsBlocked)
        {
            return null;
        }

        byte[] bytes = await this.PayloadAsync(objectId, fileName, inlineBytes).ConfigureAwait(true);
        string? savedPath = await filePicker.SaveFileWithPathAsync(fileName, bytes).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            this.Remember(messageId, savedPath);
        }

        return savedPath;
    }

    /// <summary>Saves to the downloads folder (unless already saved), reveals the file and returns the path.</summary>
    public async Task<string?> RevealAsync(Guid messageId, Guid objectId, string fileName, byte[]? inlineBytes, string? existingPath)
    {
        if (this.IsBlocked)
        {
            return null;
        }

        byte[] bytes = string.IsNullOrWhiteSpace(existingPath)
            ? await this.PayloadAsync(objectId, fileName, inlineBytes).ConfigureAwait(true)
            : [];
        string? savedPath = await filePicker.SaveToDownloadsAndRevealAsync(fileName, bytes, existingPath).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            this.Remember(messageId, savedPath);
        }

        return savedPath;
    }

    /// <summary>Saves to the downloads folder (unless already saved), opens the file and returns the path.</summary>
    public async Task<string?> OpenAsync(Guid messageId, Guid objectId, string fileName, byte[]? inlineBytes, string? existingPath)
    {
        if (this.IsBlocked)
        {
            return null;
        }

        byte[] bytes = string.IsNullOrWhiteSpace(existingPath)
            ? await this.PayloadAsync(objectId, fileName, inlineBytes).ConfigureAwait(true)
            : [];
        string? savedPath = await filePicker.SaveToDownloadsAsync(fileName, bytes, existingPath).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(savedPath))
        {
            return null;
        }

        _ = await filePicker.OpenInDefaultAppAsync(savedPath).ConfigureAwait(true);
        this.Remember(messageId, savedPath);
        return savedPath;
    }

    private void Remember(Guid messageId, string savedPath)
    {
        cache.SetSavedAttachmentPath(messageId, savedPath);
        _ = session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
    }

    private async Task<byte[]> PayloadAsync(Guid objectId, string fileName, byte[]? inlineBytes)
    {
        if (objectId != Guid.Empty)
        {
            byte[]? downloaded = await session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
            if (downloaded is { Length: > 0 })
            {
                return downloaded;
            }
        }

        return inlineBytes is { Length: > 0 } ? inlineBytes : Encoding.UTF8.GetBytes(fileName);
    }
}
