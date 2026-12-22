// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>Builds the photo-viewer filmstrip of the active room and serves the viewer's download, like, share, copy and save callbacks.</summary>
public sealed class RoomPhotoViewerAdapter
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly IFilePickerService _filePicker;
    private readonly Func<byte[], Task>? _clipboardImageWriter;
    private readonly Func<Guid, List<ChatMessageItem>?> _messagesOf;
    private readonly Action<Guid, Guid, IReadOnlyList<ReactionSummaryItem>> _reactionsToggled;
    private readonly ActionNotice _notice;
    private readonly Action<ChatMessageItem> _share;

    /// <summary>Creates the adapter and the <see cref="PhotoViewerViewModel"/> wired to its callbacks.</summary>
    public RoomPhotoViewerAdapter(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        IFilePickerService filePicker,
        Func<byte[], Task>? clipboardImageWriter,
        Func<Guid, List<ChatMessageItem>?> messagesOf,
        Action<Guid, Guid, IReadOnlyList<ReactionSummaryItem>> reactionsToggled,
        Action<ChatMessageItem> share,
        ActionNotice notice)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(filePicker);
        ArgumentNullException.ThrowIfNull(messagesOf);
        ArgumentNullException.ThrowIfNull(reactionsToggled);
        ArgumentNullException.ThrowIfNull(share);
        ArgumentNullException.ThrowIfNull(notice);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        _filePicker = filePicker;
        _clipboardImageWriter = clipboardImageWriter;
        _messagesOf = messagesOf;
        _reactionsToggled = reactionsToggled;
        _share = share;
        _notice = notice;
        this.Viewer = new PhotoViewerViewModel(
            localization,
            this.DownloadBytesAsync,
            this.ToggleLikeAsync,
            this.ShareMessage,
            this.CopyToClipboardAsync,
            this.SaveAsync);
    }

    /// <summary>Dark Zalo-style Photo Viewer controller for inspecting conversation images.</summary>
    public PhotoViewerViewModel Viewer { get; }

    /// <summary>Opens the Photo Viewer focused on the image attached to <paramref name="targetMessageId"/>.</summary>
    public void Open(Guid targetMessageId)
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || _messagesOf(room.RoomId) is not { } messages)
        {
            return;
        }

        this.Viewer.IsSharingBlocked = IsBlocked(room);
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
                this.Viewer.SelectPhotoById));
        }

        if (photos.Count > 0)
        {
            this.Viewer.Open(room.Title, photos, targetMessageId);
        }
    }

    private async Task<byte[]?> DownloadBytesAsync(Guid messageId)
    {
        if (_messagesOf(_room.ActiveRoomId) is not { } messages)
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

    private async Task<(int Count, bool LikedByMe)> ToggleLikeAsync(Guid messageId)
    {
        Guid roomId = _room.ActiveRoomId;
        if (roomId == Guid.Empty)
        {
            return (0, false);
        }

        (bool done, (OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions) answer) = await _notice
            .RunAsync(() => _session.ToggleReactionAsync(roomId, messageId, "👍"), static a => a.Status)
            .ConfigureAwait(true);
        if (!done)
        {
            return LikeOf(this.ReactionsOf(roomId, messageId));
        }

        _reactionsToggled(roomId, messageId, answer.Reactions);
        return LikeOf(answer.Reactions);
    }

    private IReadOnlyList<ReactionSummaryItem> ReactionsOf(Guid roomId, Guid messageId)
        => _messagesOf(roomId)?.Find(m => m.MessageId == messageId)?.Reactions ?? [];

    private static (int Count, bool LikedByMe) LikeOf(IReadOnlyList<ReactionSummaryItem> reactions)
    {
        for (int i = 0; i < reactions.Count; i++)
        {
            if (string.Equals(reactions[i].Emoji, "👍", StringComparison.Ordinal))
            {
                return (reactions[i].Count, reactions[i].ReactedByMe);
            }
        }

        return (0, false);
    }

    private static bool IsBlocked(ConversationRoomItem? room)
        => room is { Section: not WorkspaceSection.Omnichannel, IsSharingBlocked: true };

    /// <summary>Opens the forward flow for the message with <paramref name="messageId"/> unless the room blocks sharing.</summary>
    public void ShareMessage(Guid messageId)
    {
        if (IsBlocked(_room.ActiveRoom) || _messagesOf(_room.ActiveRoomId) is not { } messages)
        {
            return;
        }

        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i].MessageId == messageId)
            {
                _share(messages[i]);
                break;
            }
        }
    }

    /// <summary>Copies the image of the message with <paramref name="messageId"/> to the clipboard (no-op when blocked or unavailable).</summary>
    public async Task CopyPhotoAsync(Guid messageId)
    {
        byte[]? bytes = await this.DownloadBytesAsync(messageId).ConfigureAwait(true);
        if (bytes is { Length: > 0 })
        {
            await this.CopyToClipboardAsync(bytes).ConfigureAwait(true);
        }
    }

    private Task CopyToClipboardAsync(byte[] bytes)
        => _clipboardImageWriter is null || bytes.Length == 0 || IsBlocked(_room.ActiveRoom)
            ? Task.CompletedTask
            : _clipboardImageWriter(bytes);

    private async Task SaveAsync(Guid objectId, string fileName, byte[]? cachedBytes)
    {
        if (IsBlocked(_room.ActiveRoom))
        {
            return;
        }

        byte[]? data = cachedBytes;
        if ((data is null || data.Length == 0) && objectId != Guid.Empty)
        {
            data = await _session.TryReadCachedObjectBytesAsync(objectId).ConfigureAwait(true)
                ?? await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
        }

        if (data is { Length: > 0 })
        {
            _ = await _filePicker.SaveFileAsync(fileName, data).ConfigureAwait(true);
        }
    }
}
