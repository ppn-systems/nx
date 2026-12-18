// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Dark Zalo-style Photo Viewer controller for inspecting conversation images.</summary>
    public PhotoViewerViewModel PhotoViewer { get; }

    /// <summary>Opens the Photo Viewer focused on the image attached to <paramref name="targetMessageId"/>.</summary>
    public void OpenPhotoViewer(Guid targetMessageId)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || !_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        DateTime localToday = nowUtc.ToLocalTime().Date;
        List<PhotoFilmstripItemViewModel> photos = [];

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.IsRecalled || msg.Attachment is not { IsImage: true } att)
            {
                continue;
            }

            DateTimeOffset localTime = msg.CreatedAtUtc.ToLocalTime();
            string dateKey = localTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string dateHeader = localTime.Date == localToday || localTime.Date == localToday.AddDays(-1)
                ? RelativeTimeFormatter.FormatDateHeader(msg.CreatedAtUtc, nowUtc, _loc)
                : localTime.ToString("dd/MM", CultureInfo.InvariantCulture);
            string sentText = string.Create(
                CultureInfo.InvariantCulture,
                $"{RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc)} {RelativeTimeFormatter.FormatDateHeader(msg.CreatedAtUtc, nowUtc, _loc)}");

            int likeCount = 0;
            bool likedByMe = false;
            for (int r = 0; r < msg.Reactions.Count; r++)
            {
                if (string.Equals(msg.Reactions[r].Emoji, "👍", StringComparison.Ordinal))
                {
                    likeCount = msg.Reactions[r].Count;
                    likedByMe = msg.Reactions[r].ReactedByMe;
                    break;
                }
            }

            photos.Add(new PhotoFilmstripItemViewModel(
                msg.MessageId,
                att.ObjectId,
                att.FileName,
                msg.SenderName,
                VietnameseTextFolder.ExtractInitials(msg.SenderName),
                msg.SenderColorIndex,
                msg.CreatedAtUtc,
                dateKey,
                dateHeader,
                sentText,
                att.ImageBytes,
                likeCount,
                likedByMe,
                this.SelectPhotoInViewer));
        }

        if (photos.Count > 0)
        {
            this.PhotoViewer.Open(room.Title, photos, targetMessageId);
        }
    }

    private void SelectPhotoInViewer(Guid messageId) => this.PhotoViewer.SelectPhotoById(messageId);

    private async Task<byte[]?> DownloadPhotoBytesForViewerAsync(Guid messageId)
    {
        if (!_cache.TryGetRoomMessages(this.ActiveRoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return null;
        }

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.MessageId != messageId || msg.Attachment is not { } att)
            {
                continue;
            }

            if (att.ImageBytes is { Length: > 0 })
            {
                return att.ImageBytes;
            }

            if (att.ObjectId == Guid.Empty)
            {
                return null;
            }

            byte[]? downloaded = await _session.TryReadCachedObjectBytesAsync(att.ObjectId).ConfigureAwait(true)
                ?? await _session.DownloadObjectBytesAsync(att.ObjectId).ConfigureAwait(true);
            if (downloaded is { Length: > 0 })
            {
                messages[i] = msg with { Attachment = att with { ImageBytes = downloaded } };
            }

            return downloaded;
        }

        return null;
    }

    private async Task<(int Count, bool LikedByMe)> TogglePhotoLikeAsync(Guid messageId)
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            return (0, false);
        }

        IReadOnlyList<ReactionSummaryItem> updated = await _session
            .ToggleReactionAsync(this.ActiveRoomId, messageId, "👍")
            .ConfigureAwait(true);

        _cache.UpdateMessageReactions(this.ActiveRoomId, messageId, updated);
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null)
        {
            this.RebuildTimeline(room);
        }

        for (int i = 0; i < updated.Count; i++)
        {
            if (string.Equals(updated[i].Emoji, "👍", StringComparison.Ordinal))
            {
                return (updated[i].Count, updated[i].ReactedByMe);
            }
        }

        return (0, false);
    }

    private void SharePhotoFromViewer(Guid messageId)
    {
        if (!_cache.TryGetRoomMessages(this.ActiveRoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return;
        }

        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i].MessageId == messageId)
            {
                this.OpenShareMessageModalCore(messages[i]);
                break;
            }
        }
    }

    private Task CopyPhotoToClipboardAsync(byte[] bytes)
        => _clipboardImageWriter is null || bytes.Length == 0
            ? Task.CompletedTask
            : _clipboardImageWriter(bytes);

    private async Task SavePhotoFromViewerAsync(Guid objectId, string fileName, byte[]? cachedBytes)
    {
        byte[]? data = cachedBytes;
        if ((data is null || data.Length == 0) && objectId != Guid.Empty)
        {
            data = await _session.TryReadCachedObjectBytesAsync(objectId).ConfigureAwait(true)
                ?? await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
        }

        if (data is { Length: > 0 })
        {
            _ = await _filePickerService.SaveFileAsync(fileName, data).ConfigureAwait(true);
        }
    }
}
