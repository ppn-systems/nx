// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>Shared photos, videos, files and links of the active room.</summary>
public sealed partial class RoomSharedMediaViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<Guid, IReadOnlyList<ChatMessageItem>?> _messagesOf;
    private readonly Action<Guid> _jumpToMessage;
    private readonly Func<Guid, string, Task<bool>> _download;
    private readonly Action<int>? _onBulkDownloadFailed;
    private readonly Func<Guid, Guid, string, Task<AttachmentDownloadOutcome>>? _bulkDownload;
    private readonly Action<int>? _onBulkDownloadSaved;
    private readonly Action<Guid> _openImagePreview;
    private readonly Action<string> _openExternalLink;
    private readonly Func<bool> _isSharingBlocked;
    private readonly SharedMediaItemActions? _itemActions;
    private readonly HashSet<(Guid, Guid, string)> _selectedKeys = [];
    private readonly Func<bool> _showsLinks;
    private Guid _lastRoomId;

    // The links found in each body, kept until the body changes. No body is read while nothing shows links: the
    // lists then hold the links found before.
    private Dictionary<Guid, (string Body, string[] Links)> _links = [];

    // What of the messages the lists were built from, so that a change that alters none of it builds nothing.
    private List<(Guid MessageId, Guid ObjectId, bool HasBytes, string Links)> _shown = [];

    /// <summary>Creates the lists over a message provider and the host actions.</summary>
    public RoomSharedMediaViewModel(
        LocalizationService localization,
        TimeProvider time,
        Func<Guid, IReadOnlyList<ChatMessageItem>?> messagesOf,
        Action<Guid> jumpToMessage,
        Func<Guid, string, Task<bool>> download,
        Action<Guid> openImagePreview,
        Action<string> openExternalLink,
        Func<bool>? isSharingBlocked = null,
        SharedMediaItemActions? itemActions = null,
        Action<int>? onBulkDownloadFailed = null,
        Func<Guid, Guid, string, Task<AttachmentDownloadOutcome>>? bulkDownload = null,
        Action<int>? onBulkDownloadSaved = null,
        Func<bool>? showsLinks = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(messagesOf);
        ArgumentNullException.ThrowIfNull(jumpToMessage);
        ArgumentNullException.ThrowIfNull(download);
        ArgumentNullException.ThrowIfNull(openImagePreview);
        ArgumentNullException.ThrowIfNull(openExternalLink);
        _loc = localization;
        _time = time;
        _messagesOf = messagesOf;
        _jumpToMessage = jumpToMessage;
        _download = download;
        _openImagePreview = openImagePreview;
        _openExternalLink = openExternalLink;
        _isSharingBlocked = isSharingBlocked ?? (static () => false);
        _itemActions = itemActions;
        _onBulkDownloadFailed = onBulkDownloadFailed;
        _bulkDownload = bulkDownload;
        _onBulkDownloadSaved = onBulkDownloadSaved;
        _showsLinks = showsLinks ?? (static () => true);
        this.PhotosVideosTab = new SharedMediaTabViewModel(localization, time, supportsSearch: false);
        this.FilesTab = new SharedMediaTabViewModel(localization, time, supportsSearch: true, supportsTypeFilter: true);
        this.LinksTab = new SharedMediaTabViewModel(localization, time, supportsSearch: true);
        this.PhotosVideosTab.Groups.CollectionChanged += (_, _) => this.RefreshSelection();
        this.FilesTab.Groups.CollectionChanged += (_, _) => this.RefreshSelection();
        this.LinksTab.Groups.CollectionChanged += (_, _) => this.RefreshSelection();
    }

    /// <summary>Filtered, date-grouped view of <see cref="PhotosVideos"/>.</summary>
    public SharedMediaTabViewModel PhotosVideosTab { get; }

    /// <summary>Filtered, date-grouped view of <see cref="Files"/>.</summary>
    public SharedMediaTabViewModel FilesTab { get; }

    /// <summary>Filtered, date-grouped view of <see cref="Links"/>.</summary>
    public SharedMediaTabViewModel LinksTab { get; }

    /// <summary>All shared photos and videos in the active room.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> PhotosVideos { get; } = [];

    /// <summary>Up to 8 recent photos/videos shown in the overview section.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> PhotosVideosPreview { get; } = [];

    /// <summary>All shared document files in the active room.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> Files { get; } = [];

    /// <summary>Up to 3 recent files shown in the overview section.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> FilesPreview { get; } = [];

    /// <summary>All shared HTTP/HTTPS links extracted from messages in the active room.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> Links { get; } = [];

    /// <summary>Up to 3 recent links shown in the overview section.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> LinksPreview { get; } = [];

    /// <summary>True when shared photos or videos exist.</summary>
    [ObservableProperty]
    public partial bool HasPhotosVideos { get; set; }

    /// <summary>True when shared files exist.</summary>
    [ObservableProperty]
    public partial bool HasFiles { get; set; }

    /// <summary>True when shared links exist.</summary>
    [ObservableProperty]
    public partial bool HasLinks { get; set; }

    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    /// <summary>Rebuilds every list from the cached messages of the given room, newest first.</summary>
    public void Rebuild(Guid roomId)
    {
        List<SharedMediaEntryViewModel> photos = [];
        List<SharedMediaEntryViewModel> files = [];
        List<SharedMediaEntryViewModel> links = [];
        DateTimeOffset now = _time.GetUtcNow();

        IReadOnlyList<ChatMessageItem>? messages = _messagesOf(roomId);
        _shown = this.Listed(messages);
        if (messages is not null)
        {
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                ChatMessageItem m = messages[i];
                if (m.IsRecalled)
                {
                    continue;
                }

                string ts = RelativeTimeFormatter.FormatShort(m.CreatedAtUtc, now, _loc);
                if (m.Attachment is { } att)
                {
                    SharedMediaKind kind = SharedMediaKindClassifier.Classify(att.ContentType, att.FileName, att.IsImage);
                    SharedMediaEntryViewModel entry = new(
                        m.MessageId,
                        att.ObjectId,
                        att.FileName,
                        att.FileSizeLabel,
                        m.SenderName,
                        ts,
                        att.IsImage,
                        att.ImageBytes,
                        _jumpToMessage,
                        _download,
                        att.IsImage ? _openImagePreview : null,
                        isSharingBlocked: _isSharingBlocked,
                        senderId: m.SenderId,
                        isMine: m.IsMine,
                        createdAtUtc: m.CreatedAtUtc,
                        kind: kind,
                        senderColorIndex: m.SenderColorIndex,
                        actions: _itemActions,
                        onSelectionToggled: this.OnEntrySelectionToggled);

                    if (kind is SharedMediaKind.Image or SharedMediaKind.Video)
                    {
                        photos.Add(entry);
                    }
                    else
                    {
                        files.Add(entry);
                    }
                }

                if (_links.TryGetValue(m.MessageId, out (string Body, string[] Links) found))
                {
                    for (int k = 0; k < found.Links.Length; k++)
                    {
                        string rawUrl = found.Links[k];
                        if (!ExternalLinkValidator.TryNormalizeExternalUri(rawUrl, out Uri? parsedUri) || parsedUri is null)
                        {
                            continue;
                        }

                        string domainLabel = !string.IsNullOrEmpty(parsedUri.Host)
                            ? parsedUri.Host
                            : m.SenderName;
                        links.Add(new SharedMediaEntryViewModel(
                            m.MessageId,
                            Guid.Empty,
                            parsedUri.OriginalString,
                            domainLabel,
                            m.SenderName,
                            ts,
                            isImage: false,
                            thumbnailBytes: null,
                            _jumpToMessage,
                            _download,
                            onOpenExternalLink: _openExternalLink,
                            isSharingBlocked: _isSharingBlocked,
                            senderId: m.SenderId,
                            isMine: m.IsMine,
                            createdAtUtc: m.CreatedAtUtc,
                            senderColorIndex: m.SenderColorIndex,
                            actions: _itemActions,
                            isLink: true,
                            onSelectionToggled: this.OnEntrySelectionToggled));
                    }
                }
            }
        }

        this.PhotosVideos.ReplaceAll(photos);
        this.PhotosVideosPreview.ReplaceAll(photos.Count > 8 ? photos.GetRange(0, 8) : photos);
        this.HasPhotosVideos = photos.Count > 0;

        this.Files.ReplaceAll(files);
        this.FilesPreview.ReplaceAll(files.Count > 3 ? files.GetRange(0, 3) : files);
        this.HasFiles = files.Count > 0;

        this.Links.ReplaceAll(links);
        this.LinksPreview.ReplaceAll(links.Count > 3 ? links.GetRange(0, 3) : links);
        this.HasLinks = links.Count > 0;

        if (roomId != _lastRoomId)
        {
            this.PhotosVideosTab.ClearFiltersCommand.Execute(null);
            this.FilesTab.ClearFiltersCommand.Execute(null);
            this.LinksTab.ClearFiltersCommand.Execute(null);
            _lastRoomId = roomId;
            this.ClearSelection();
        }
        else
        {
            foreach (SharedMediaEntryViewModel e in photos.Concat(files).Concat(links))
            {
                e.IsSelected = _selectedKeys.Contains(e.SelectionKey);
            }
        }

        this.PhotosVideosTab.SetSource(photos);
        this.FilesTab.SetSource(files);
        this.LinksTab.SetSource(links);
        this.RefreshSelection();
    }

    /// <summary>
    /// Rebuilds the lists when the panel shows this room and a file, picture or link of it came, went or changed.
    /// </summary>
    internal void Follow(Guid roomId)
    {
        if (roomId != _lastRoomId)
        {
            return;
        }

        IReadOnlyList<ChatMessageItem>? messages = _messagesOf(roomId);
        List<(Guid MessageId, Guid ObjectId, bool HasBytes, string Links)> listed = this.Listed(messages);
        if (listed.SequenceEqual(_shown))
        {
            return;
        }

        // A picture that only got or lost its bytes changes its own tile: the rows stay.
        if (listed.Select(static l => (l.MessageId, l.ObjectId, l.Links)).SequenceEqual(_shown.Select(static l => (l.MessageId, l.ObjectId, l.Links))))
        {
            _shown = listed;
            this.ShowBytes(messages);
            return;
        }

        this.Rebuild(roomId);
    }

    private void ShowBytes(IReadOnlyList<ChatMessageItem>? messages)
    {
        Dictionary<(Guid, Guid), byte[]?> bytes = [];
        for (int i = 0; i < messages?.Count; i++)
        {
            if (messages[i].Attachment is { } attachment)
            {
                bytes[(messages[i].MessageId, attachment.ObjectId)] = attachment.ImageBytes;
            }
        }

        foreach (SharedMediaEntryViewModel entry in this.PhotosVideos.Concat(this.Files))
        {
            if (bytes.TryGetValue((entry.MessageId, entry.ObjectId), out byte[]? now))
            {
                entry.ThumbnailBytes = now;
            }
        }
    }

    /// <summary>Looks for the links that arrived while nothing showed them, once something does.</summary>
    internal void ShowLinksLeftOut()
    {
        if (_showsLinks())
        {
            this.Follow(_lastRoomId);
        }
    }

    private List<(Guid MessageId, Guid ObjectId, bool HasBytes, string Links)> Listed(IReadOnlyList<ChatMessageItem>? messages)
    {
        bool shows = _showsLinks();
        // Made anew, so that a message that is gone leaves nothing of its text here.
        Dictionary<Guid, (string Body, string[] Links)> kept = [];
        List<(Guid, Guid, bool, string)> listed = [];
        for (int i = 0; i < messages?.Count; i++)
        {
            ChatMessageItem m = messages[i];
            if (m.IsRecalled)
            {
                continue;
            }

            string links = string.Empty;
            if (!string.IsNullOrWhiteSpace(m.Body))
            {
                string[]? found = _links.TryGetValue(m.MessageId, out (string Body, string[] Links) held) && held.Body == m.Body ? held.Links
                    : shows ? [.. UrlPattern().Matches(m.Body).Select(static match => match.Value)]
                    : null;
                if (found is not null)
                {
                    kept[m.MessageId] = (m.Body, found);
                    links = string.Join(' ', found);
                }
            }

            if (m.Attachment is not null || links.Length > 0)
            {
                listed.Add((m.MessageId, m.Attachment?.ObjectId ?? Guid.Empty, m.Attachment?.ImageBytes is not null, links));
            }
        }

        _links = kept;
        return listed;
    }

    /// <summary>Re-evaluates the sharing-gated flags of every row after the sharing flag flipped.</summary>
    public void NotifySharingBlockedChanged()
    {
        foreach (SharedMediaEntryViewModel entry in this.PhotosVideos.Concat(this.Files).Concat(this.Links))
        {
            entry.NotifySharingBlockedChanged();
        }

        this.RefreshSelection();
    }

    /// <summary>True while the panel is in multi-select mode.</summary>
    [ObservableProperty]
    public partial bool IsSelecting { get; set; }

    /// <summary>Number of selected rows that are visible under the current filters.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(SelectedCountText))]
    public partial int SelectedCount { get; set; }

    /// <summary>True when at least one visible row is selected.</summary>
    public bool HasSelection => this.SelectedCount > 0;

    /// <summary>Localized "N selected" label.</summary>
    public string SelectedCountText => _loc.Format("MediaSelectionCountFormat", this.SelectedCount);

    /// <summary>True when the room allows sharing and a selected row is a downloadable attachment.</summary>
    [ObservableProperty]
    public partial bool CanBulkDownload { get; set; }

    /// <summary>True when a selected row supports Delete for me.</summary>
    [ObservableProperty]
    public partial bool CanBulkDeleteForMe { get; set; }

    /// <summary>Clears the selection and leaves selection mode.</summary>
    public void ClearSelection()
    {
        this.IsSelecting = false;
        _selectedKeys.Clear();
        foreach (SharedMediaEntryViewModel entry in this.PhotosVideos.Concat(this.Files).Concat(this.Links))
        {
            entry.IsSelected = false;
        }

        this.RefreshSelection();
    }

    [RelayCommand]
    private void EnterSelection() => this.IsSelecting = true;

    [RelayCommand]
    private void ExitSelection() => this.ClearSelection();

    [RelayCommand]
    private async Task BulkDownloadAsync()
    {
        if (_isSharingBlocked())
        {
            return;
        }

        List<SharedMediaEntryViewModel> snapshot = this.SelectedEntries();
        Guid roomId = _lastRoomId;
        HashSet<(Guid, Guid, string)> failed = [];
        int saved = 0;
        foreach (SharedMediaEntryViewModel entry in snapshot)
        {
            if (entry.IsLink)
            {
                continue;
            }

            // The room the batch started in decides for every item, whatever room is shown by now.
            AttachmentDownloadOutcome outcome = _bulkDownload is null
                ? await entry.TryDownloadAsync().ConfigureAwait(true) ? AttachmentDownloadOutcome.NotSaved : AttachmentDownloadOutcome.Failed
                : await _bulkDownload(roomId, entry.ObjectId, entry.FileName).ConfigureAwait(true);
            if (outcome == AttachmentDownloadOutcome.Failed)
            {
                _ = failed.Add(entry.SelectionKey);
            }
            else if (outcome == AttachmentDownloadOutcome.Saved)
            {
                saved++;
            }
        }

        if (failed.Count == 0)
        {
            _onBulkDownloadSaved?.Invoke(saved);
            this.ClearSelection();
            return;
        }

        // Another room has its own selection: only the count is still of use there.
        if (roomId == _lastRoomId)
        {
            _selectedKeys.IntersectWith(failed);
            foreach (SharedMediaEntryViewModel entry in this.PhotosVideos.Concat(this.Files).Concat(this.Links))
            {
                entry.IsSelected = _selectedKeys.Contains(entry.SelectionKey);
            }

            this.RefreshSelection();
        }

        _onBulkDownloadFailed?.Invoke(failed.Count);
    }

    [RelayCommand]
    private void BulkDeleteForMe()
    {
        List<SharedMediaEntryViewModel> snapshot = this.SelectedEntries();
        HashSet<Guid> seen = [];
        foreach (SharedMediaEntryViewModel entry in snapshot)
        {
            if (entry.CanDeleteForMe && seen.Add(entry.MessageId))
            {
                entry.DeleteForMeCommand.Execute(null);
            }
        }

        this.ClearSelection();
    }

    private void OnEntrySelectionToggled(SharedMediaEntryViewModel entry)
    {
        if (entry.IsSelected)
        {
            _ = _selectedKeys.Add(entry.SelectionKey);
        }
        else
        {
            _ = _selectedKeys.Remove(entry.SelectionKey);
        }

        this.RefreshSelection();
    }

    private List<SharedMediaEntryViewModel> SelectedEntries()
    {
        List<SharedMediaEntryViewModel> result = [];
        foreach (SharedMediaTabViewModel tab in new[] { this.PhotosVideosTab, this.FilesTab, this.LinksTab })
        {
            foreach (SharedMediaDateGroupViewModel group in tab.Groups)
            {
                foreach (SharedMediaEntryViewModel entry in group.Items)
                {
                    if (_selectedKeys.Contains(entry.SelectionKey))
                    {
                        result.Add(entry);
                    }
                }
            }
        }

        return result;
    }

    private void RefreshSelection()
    {
        List<SharedMediaEntryViewModel> selected = this.SelectedEntries();
        this.SelectedCount = selected.Count;
        this.CanBulkDownload = !_isSharingBlocked() && selected.Any(static e => e.CanDownloadAttachment);
        this.CanBulkDeleteForMe = selected.Any(static e => e.CanDeleteForMe);
    }
}
