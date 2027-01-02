// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>
/// Builds the photo-viewer filmstrip of the active room and serves the viewer's download, like, share, copy and save
/// callbacks, all of them for the room it was opened from: the viewer can stay open while another room is shown.
/// </summary>
public sealed class RoomPhotoViewerAdapter : IDisposable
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
    private readonly Func<Guid, bool> _isRoomBlocked;
    private readonly Func<Guid, ConversationRoomItem?> _roomOf;
    private readonly Func<Guid, bool> _isMessageOver;
    private readonly Func<Guid, RemovedFileKind> _removedFileOf;
    private readonly IUIDispatcher _dispatcher;
    private ITimer? _expiry;

    // Pictures an action still works on: the viewer may have closed or moved on, and they can be withdrawn all the same.
    private readonly List<(Guid RoomId, PhotoFilmstripItemViewModel Photo)> _held = [];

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
        ActionNotice notice,
        Func<Guid, bool> isRoomBlocked,
        Func<Guid, ConversationRoomItem?> roomOf,
        IUIDispatcher dispatcher,
        Func<Guid, bool> isMessageOver,
        Func<Guid, RemovedFileKind>? removedFileOf = null)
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
        ArgumentNullException.ThrowIfNull(isRoomBlocked);
        ArgumentNullException.ThrowIfNull(roomOf);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(isMessageOver);
        _isMessageOver = isMessageOver;
        _removedFileOf = removedFileOf ?? (static _ => RemovedFileKind.None);
        _isRoomBlocked = isRoomBlocked;
        _roomOf = roomOf;
        _dispatcher = dispatcher;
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
            this.LoadPhotoAsync,
            this.ReadHeldPhotoAsync,
            this.ToggleLikeAsync,
            this.ShareFromViewer,
            this.CopyFromViewerAsync,
            this.SaveAsync);
    }

    /// <summary>Dark Zalo-style Photo Viewer controller for inspecting conversation images.</summary>
    public PhotoViewerViewModel Viewer { get; }

    // The room the pictures of the viewer are of.
    internal Guid ViewerRoomId { get; private set; }

    /// <summary>Opens the Photo Viewer focused on the image attached to <paramref name="targetMessageId"/>.</summary>
    public void Open(Guid targetMessageId)
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || _messagesOf(room.RoomId) is not { } messages)
        {
            return;
        }

        Guid previousRoomId = this.ViewerRoomId;
        this.ViewerRoomId = room.RoomId;
        this.Viewer.IsSharingBlocked = room.BlocksSharing;
        DateTimeOffset nowUtc = _time.GetUtcNow();
        DateTime localToday = nowUtc.ToLocalTime().Date;
        List<PhotoFilmstripItemViewModel> photos = [];

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.IsRecalled || msg.Attachment is not { IsImage: true } att || this.IsExpired(msg.ExpiresAtUtc))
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
                dateKey,
                dateHeader,
                sentText,
                att.ImageBytes,
                likeCount,
                likedByMe,
                this.Viewer.SelectPhotoById)
            {
                RoomSeq = msg.RoomSeq,
                ExpiresAtUtc = msg.ExpiresAtUtc,
            });
        }

        if (photos.Count > 0)
        {
            this.ReadRoomRules(room);
            this.Viewer.Open(room.Title, photos, targetMessageId);
            this.WatchExpiry();
        }
        else
        {
            // The viewer, if open, still shows the pictures of the room before.
            this.ViewerRoomId = previousRoomId;
            this.RefreshSharingBlocked();
        }
    }

    /// <summary>Re-reads the sharing flag of the room the viewer was opened from, which need not be the one shown now.</summary>
    public void RefreshSharingBlocked() => this.Viewer.IsSharingBlocked = _isRoomBlocked(this.ViewerRoomId);

    // The member can leave or join the room under an open viewer. Every picture of it is a file of its message.
    private void ReadRoomRules(ConversationRoomItem room)
    {
        this.Viewer.CanLike = !MessageActionPolicy.IsReadOnly(room);
        this.Viewer.CanForward = MessageActionPolicy.CanForward(room, hasFile: true);
        this.Viewer.SavesHeldOnly = !MessageActionPolicy.OffersFile(MessageActionPolicy.IsReadOnly(room), isHeldOnDevice: false);
    }

    // What the timeline holds now: recalled and expired pictures leave the viewer; with its room gone it closes.
    // A picture an administrator removed stays in its place, and the notice stands where it was.
    internal void Refresh()
    {
        if (!this.Viewer.IsOpen)
        {
            return;
        }

        if (_roomOf(this.ViewerRoomId) is not { } room)
        {
            this.Viewer.Withdraw(static _ => true);
            return;
        }

        this.ReadRoomRules(room);

        List<ChatMessageItem>? messages = _messagesOf(this.ViewerRoomId);
        foreach (PhotoFilmstripItemViewModel photo in this.Viewer.AllPhotos)
        {
            if (!photo.IsRemoved && this.RemovedFileOf(photo.MessageId, messages) is RemovedFileKind kind and not RemovedFileKind.None)
            {
                photo.ShowRemoved(RoomPreviewText.RemovedFileNotice(kind, _loc));
            }
        }

        this.Viewer.Withdraw(photo =>
        {
            ChatMessageItem? row = messages?.Find(m => m.MessageId == photo.MessageId);
            return photo.IsRemoved
                ? _isMessageOver(photo.MessageId) || this.IsExpired(row?.ExpiresAtUtc ?? photo.ExpiresAtUtc) || row is { IsRecalled: true }
                : this.IsGone(photo, row);
        });
        this.WatchExpiry();
    }

    // Removed on this device.
    internal void Withdraw(Guid roomId, Guid messageId) => this.WithdrawFrom(roomId, photo => photo.MessageId == messageId);

    // The history of the room was cleared.
    internal void WithdrawAll(Guid roomId) => this.WithdrawFrom(roomId, static _ => true);

    // A page of the room was loaded from the server: what it spans and the room no longer holds is gone.
    internal void PageLoaded(Guid roomId, IReadOnlyList<ChatMessageItem> page)
    {
        // An empty page is the whole room.
        long oldest = page.Count == 0 ? long.MinValue : long.MaxValue;
        for (int i = 0; i < page.Count; i++)
        {
            if (page[i].RoomSeq != 0)
            {
                oldest = Math.Min(oldest, page[i].RoomSeq);
            }
        }

        if (_messagesOf(roomId) is { } messages)
        {
            this.WithdrawFrom(roomId, photo => photo.RoomSeq >= oldest && !messages.Exists(m => m.MessageId == photo.MessageId));
        }
        else if (page.Count == 0)
        {
            this.WithdrawAll(roomId);
        }

        this.Refresh();
    }

    /// <summary>Closes the viewer: its workspace ends.</summary>
    public void Dispose()
    {
        _expiry?.Dispose();
        _expiry = null;
        foreach ((_, PhotoFilmstripItemViewModel photo) in _held)
        {
            photo.IsWithdrawn = true;
        }

        this.Viewer.Withdraw(static _ => true);
        this.Viewer.IsOpen = false;
    }

    private void WithdrawFrom(Guid roomId, Predicate<PhotoFilmstripItemViewModel> gone)
    {
        foreach ((Guid heldRoomId, PhotoFilmstripItemViewModel photo) in _held)
        {
            if (heldRoomId == roomId && gone(photo))
            {
                photo.IsWithdrawn = true;
            }
        }

        if (roomId == this.ViewerRoomId)
        {
            this.Viewer.Withdraw(gone);
        }
    }

    private async Task<T> HoldingAsync<T>(Guid roomId, PhotoFilmstripItemViewModel photo, Func<Task<T>> action)
    {
        _held.Add((roomId, photo));
        try
        {
            return await action().ConfigureAwait(true);
        }
        finally
        {
            _ = _held.Remove((roomId, photo));
        }
    }

    // Asked by message too: the row may not be held.
    private RemovedFileKind RemovedFileOf(Guid messageId, List<ChatMessageItem>? messages)
        => messages?.Find(m => m.MessageId == messageId) is { RemovedFile: not RemovedFileKind.None } row
            ? row.RemovedFile
            : _removedFileOf(messageId);

    private bool IsExpired(DateTimeOffset? end) => end is { } at && at <= _time.GetUtcNow();

    // A row that is not held says nothing: the cache of a room that is not shown can be dropped.
    private bool IsGone(PhotoFilmstripItemViewModel photo, ChatMessageItem? row)
    {
        photo.ExpiresAtUtc = row?.ExpiresAtUtc ?? photo.ExpiresAtUtc;
        // Recalls and ends are asked by message: the row may not be held, and another may carry the same file.
        return photo.IsWithdrawn
            || _isMessageOver(photo.MessageId)
            || _removedFileOf(photo.MessageId) != RemovedFileKind.None
            || this.IsExpired(photo.ExpiresAtUtc)
            || row is { IsRecalled: true } or { Attachment: not { IsImage: true } };
    }

    private bool IsGone(PhotoFilmstripItemViewModel photo, Guid roomId)
        => _roomOf(roomId) is null || this.IsGone(photo, _messagesOf(roomId)?.Find(m => m.MessageId == photo.MessageId));

    // No push says that a disappearing message ended: the viewer looks again when the next one does.
    private void WatchExpiry()
    {
        _expiry?.Dispose();
        _expiry = null;
        DateTimeOffset? next = null;
        foreach (PhotoFilmstripItemViewModel photo in this.Viewer.AllPhotos)
        {
            if (photo.ExpiresAtUtc is { } end && (next is null || end < next))
            {
                next = end;
            }
        }

        if (this.Viewer.IsOpen && next is { } at)
        {
            TimeSpan due = at - _time.GetUtcNow();
            due = due < TimeSpan.Zero ? TimeSpan.Zero : due > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : due;
            _expiry = _time.CreateTimer(_ => _dispatcher.Post(this.Refresh), null, due, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task<byte[]?> LoadPhotoAsync(PhotoFilmstripItemViewModel photo)
    {
        Guid roomId = this.ViewerRoomId;
        // Before any fetch: the server may still hold a file that was taken away.
        if (this.IsGone(photo, roomId))
        {
            return null;
        }

        (byte[]? bytes, string failure) = await this
            .HoldingAsync(roomId, photo, () => AttachmentFetch.RunAsync(
                async () => await this.DownloadBytesAsync(roomId, photo.MessageId).ConfigureAwait(true)
                    ?? await this.ObjectBytesAsync(photo.ObjectId).ConfigureAwait(true),
                -1,
                _session,
                _loc))
            .ConfigureAwait(true);
        if (this.IsGone(photo, roomId))
        {
            return null;
        }

        // Nothing is said about a picture the member moved past, or into a viewer that was closed.
        if (bytes is null && this.Viewer.IsOpen && (this.ViewerRoomId != roomId || ReferenceEquals(this.Viewer.SelectedPhoto, photo)))
        {
            this.NoticeFor(roomId).Show(failure);
        }

        return bytes;
    }

    // From the device only, and silently: a picture that cannot be read now is loaded when it is selected.
    private async Task<byte[]?> ReadHeldPhotoAsync(PhotoFilmstripItemViewModel photo)
    {
        Guid roomId = this.ViewerRoomId;
        byte[]? bytes = null;
        _ = await this
            .HoldingAsync(roomId, photo, () => TryAsync(async () => bytes = await Task.Run(() => _session.Objects.TryReadCachedObjectBytesAsync(photo.ObjectId)).ConfigureAwait(true)))
            .ConfigureAwait(true);
        return this.IsGone(photo, roomId) ? null : bytes;
    }

    private async Task<byte[]?> ObjectBytesAsync(Guid objectId)
        => await _session.Objects.TryReadCachedObjectBytesAsync(objectId).ConfigureAwait(true)
            ?? await _session.Objects.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);

    private async Task<byte[]?> DownloadBytesAsync(Guid roomId, Guid messageId)
    {
        if (_messagesOf(roomId) is not { } messages)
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

            return await this.ObjectBytesAsync(att.ObjectId).ConfigureAwait(true);
        }

        return null;
    }

    // Null when the like was not done.
    private async Task<(int Count, bool LikedByMe)?> ToggleLikeAsync(PhotoFilmstripItemViewModel photo)
    {
        this.Refresh();
        Guid roomId = this.ViewerRoomId;
        if (this.IsGone(photo, roomId) || !this.Viewer.CanLike)
        {
            return null;
        }

        // Told where the member is when the answer comes, so it is collected apart first.
        ActionNotice attempt = new(_loc);
        this.Viewer.Notice.Show(string.Empty);
        (bool done, (OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions) answer) = await this
            .HoldingAsync(roomId, photo, () => attempt.RunAsync(() => _session.Reactions.ToggleReactionAsync(roomId, photo.MessageId, "👍"), static a => a.Status))
            .ConfigureAwait(true);
        if (!done)
        {
            this.NoticeFor(roomId).Show(attempt.Text);
            return null;
        }

        if (this.IsGone(photo, roomId))
        {
            return null;
        }

        _reactionsToggled(roomId, photo.MessageId, answer.Reactions);
        return LikeOf(answer.Reactions);
    }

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

    /// <summary>Opens the forward flow for a message of the active room unless the room blocks sharing.</summary>
    public void ShareMessage(Guid messageId)
    {
        if (_room.ActiveRoom is not { BlocksSharing: true })
        {
            _ = this.TryShare(_room.ActiveRoomId, messageId);
        }
    }

    private void ShareFromViewer(PhotoFilmstripItemViewModel photo)
    {
        this.Refresh();
        Guid roomId = this.ViewerRoomId;
        if (this.IsGone(photo, roomId) || _isRoomBlocked(roomId) || !this.Viewer.CanForward)
        {
            return;
        }

        if (!this.TryShare(roomId, photo.MessageId))
        {
            this.NoticeFor(roomId).Show(_loc.AttachmentUnavailableNotice);
        }
    }

    private bool TryShare(Guid roomId, Guid messageId)
    {
        if (_messagesOf(roomId)?.Find(m => m.MessageId == messageId) is not { } message)
        {
            return false;
        }

        _share(message);
        return true;
    }

    /// <summary>Copies the image of a message of the active room to the clipboard (no-op when blocked).</summary>
    public async Task CopyPhotoAsync(Guid messageId)
    {
        Guid roomId = _room.ActiveRoomId;
        if (_room.ActiveRoom is { BlocksSharing: true })
        {
            return;
        }

        _notice.Show(string.Empty);
        (byte[]? bytes, string failure) = await AttachmentFetch
            .RunAsync(() => this.DownloadBytesAsync(roomId, messageId), -1, _session, _loc)
            .ConfigureAwait(true);
        if (_isMessageOver(messageId))
        {
            return;
        }

        if (bytes is null)
        {
            _notice.Show(failure);
            return;
        }

        // Sharing may have been blocked while the picture was on its way.
        if (!_isRoomBlocked(roomId) && _room.ActiveRoom is not { BlocksSharing: true })
        {
            await this.WriteClipboardAsync(bytes, viewerRoomId: null).ConfigureAwait(true);
        }
    }

    // A picture can be withdrawn, or sharing blocked, while its bytes are on their way.
    private async Task CopyFromViewerAsync(PhotoFilmstripItemViewModel photo)
    {
        this.Refresh();
        Guid roomId = this.ViewerRoomId;
        if (this.IsGone(photo, roomId) || _isRoomBlocked(roomId))
        {
            return;
        }

        this.Viewer.Notice.Show(string.Empty);
        byte[]? bytes = await this
            .HoldingAsync(roomId, photo, () => this.ViewerBytesAsync(roomId, photo.ObjectId, photo.ImageBytes))
            .ConfigureAwait(true);
        if (bytes is not null && !this.IsGone(photo, roomId) && !_isRoomBlocked(roomId))
        {
            await this.WriteClipboardAsync(bytes, roomId).ConfigureAwait(true);
        }
    }

    private async Task SaveAsync(PhotoFilmstripItemViewModel photo)
    {
        this.Refresh();
        Guid roomId = this.ViewerRoomId;
        if (this.IsGone(photo, roomId) || _isRoomBlocked(roomId))
        {
            return;
        }

        this.Viewer.Notice.Show(string.Empty);
        byte[]? data = await this
            .HoldingAsync(roomId, photo, () => this.ViewerBytesAsync(roomId, photo.ObjectId, photo.ImageBytes))
            .ConfigureAwait(true);
        if (data is null || this.IsGone(photo, roomId) || _isRoomBlocked(roomId))
        {
            return;
        }

        bool saved = false;
        if (!await TryAsync(async () => saved = await _filePicker.SaveFileAsync(photo.FileName, data).ConfigureAwait(true)).ConfigureAwait(true))
        {
            this.NoticeFor(roomId).Show(_loc.AttachmentSaveFailedNotice);
        }
        else if (saved && _filePicker.IsHandheld)
        {
            this.NoticeFor(roomId).Show(_loc.AttachmentSavedNotice);
        }
    }

    // The bytes the viewer holds, else the cache or a download; null after telling why there are none.
    private async Task<byte[]?> ViewerBytesAsync(Guid roomId, Guid objectId, byte[]? heldBytes)
    {
        if (heldBytes is { Length: > 0 })
        {
            return heldBytes;
        }

        byte[]? data = null;
        string failure = _loc.AttachmentUnavailableNotice;
        if (objectId != Guid.Empty)
        {
            (data, failure) = await AttachmentFetch
                .RunAsync(
                    () => this.ObjectBytesAsync(objectId),
                    -1,
                    _session,
                    _loc)
                .ConfigureAwait(true);
        }

        if (data is null)
        {
            this.NoticeFor(roomId).Show(failure);
        }

        return data;
    }

    private async Task WriteClipboardAsync(byte[] bytes, Guid? viewerRoomId)
    {
        if (_clipboardImageWriter is null || !await TryAsync(() => _clipboardImageWriter(bytes)).ConfigureAwait(true))
        {
            this.NoticeFor(viewerRoomId).Show(_loc.ActionFailedNotice);
        }
    }

    // A viewer closed, or showing another room by now, can no longer tell about this one: the main window does.
    private ActionNotice NoticeFor(Guid? viewerRoomId)
        => this.Viewer.IsOpen && viewerRoomId == this.ViewerRoomId ? this.Viewer.Notice : _notice;

    // False when the action threw. What it answers is not looked at: a cancelled dialog is not a failure.
    private static async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
            return true;
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            SessionCallGuard.Record(ex);
            return false;
        }
    }
}
