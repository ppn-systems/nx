// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>
/// Presentation row for a shared photo, video, file, or link inside the conversation details drawer.
/// </summary>
public sealed partial class SharedMediaEntryViewModel : ObservableObject
{
    private readonly SharedMediaRowActions _actions;
    private readonly bool _messageHasFile;

    /// <summary>Initializes a new <see cref="SharedMediaEntryViewModel"/>.</summary>
    public SharedMediaEntryViewModel(SharedMediaEntryContent content, SharedMediaRowActions actions)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(actions);
        this.MessageId = content.MessageId;
        _messageHasFile = content.MessageHasFile;
        this.ObjectId = content.ObjectId;
        this.FileName = content.FileName;
        this.SizeLabel = content.SizeLabel;
        this.SenderName = content.SenderName;
        this.TimestampText = content.TimestampText;
        this.IsImage = content.IsImage;
        this.ThumbnailBytes = content.ThumbnailBytes;
        (int badgeKind, string badgeText) = FileBadgeClassifier.Classify(content.FileName, content.IsImage);
        this.FileBadgeKind = badgeKind;
        this.FileBadgeText = badgeText;
        this.SenderId = content.SenderId;
        this.IsMine = content.IsMine;
        this.CreatedAtUtc = content.CreatedAtUtc;
        this.Kind = content.Kind;
        this.SenderColorIndex = content.SenderColorIndex;
        this.IsLink = content.IsLink;
        _actions = actions;
    }

    private bool Blocked => _actions.IsSharingBlocked?.Invoke() ?? false;

    /// <summary>False while the active room blocks sharing, hiding the download button (the download choke point refuses as well).</summary>
    public bool CanDownload => !this.Blocked && (this.IsLink || this.OffersFile);

    private bool OffersFile => _actions.ActiveRoom?.Invoke() is not { } room
        || MessageActionPolicy.OffersFile(MessageActionPolicy.IsReadOnly(room), _actions.IsFileHeld?.Invoke(this.MessageId, this.ObjectId) == true);

    /// <summary>Row opacity: dimmed while the room blocks sharing (the row stays hittable so its context menu still opens).</summary>
    public double FileRowOpacity => this.CanDownload ? 1.0 : 0.5;

    /// <summary>True when the row is a link extracted from a message body.</summary>
    public bool IsLink { get; }

    /// <summary>Localization for the context-menu labels (null when no item actions are wired).</summary>
    public LocalizationService? L => _actions.Items?.Localization;

    /// <summary>True when Copy is available (link URL or image) and the room does not block sharing.</summary>
    public bool CanCopy => !this.Blocked
        && !this.IsUndecodable
        && (this.IsLink ? _actions.Items?.CopyText is not null : this.Kind == SharedMediaKind.Image && _actions.Items?.CopyImage is not null);

    /// <summary>True when Forward is available, the room does not block sharing and the message may leave it.</summary>
    public bool CanForward => !this.Blocked && _actions.Items?.Forward is not null
        && (_actions.ActiveRoom?.Invoke() is not { } room || MessageActionPolicy.CanForward(room, _messageHasFile));

    /// <summary>True when Save to device is available (attachments only) and the room does not block sharing.</summary>
    public bool CanSaveToDevice => !this.Blocked && !this.IsLink && this.OffersFile && _actions.Items?.SaveToDevice is not null;

    /// <summary>True when the attachment can be downloaded (attachments only) and the room does not block sharing.</summary>
    public bool CanDownloadAttachment => !this.IsLink && this.CanDownload;

    /// <summary>True when the source message can be jumped to (never gated by sharing).</summary>
    public bool CanJumpToMessage => _actions.JumpToMessage is not null;

    /// <summary>True when Delete for me is available: never gated by sharing, and not in a room that is only read.</summary>
    public bool CanDeleteForMe => _actions.Items?.DeleteForMe is not null
        && (_actions.ActiveRoom?.Invoke() is not { } room || !MessageActionPolicy.IsReadOnly(room));

    /// <summary>Raises change notification for the sharing-gated flags after the room's sharing flag flipped.</summary>
    public void NotifySharingBlockedChanged()
    {
        this.OnPropertyChanged(nameof(this.CanDownload));
        this.OnPropertyChanged(nameof(this.FileRowOpacity));
        this.OnPropertyChanged(nameof(this.CanCopy));
        this.OnPropertyChanged(nameof(this.CanForward));
        this.OnPropertyChanged(nameof(this.CanSaveToDevice));
        this.OnPropertyChanged(nameof(this.CanDownloadAttachment));
    }

    /// <summary>Source message identifier.</summary>
    public Guid MessageId { get; }

    /// <summary>S3 storage object identifier.</summary>
    public Guid ObjectId { get; }

    /// <summary>File name or link URL.</summary>
    public string FileName { get; }

    /// <summary>Formatted file size or domain.</summary>
    public string SizeLabel { get; }

    /// <summary>Sender display name.</summary>
    public string SenderName { get; }

    /// <summary>Sender account identifier (empty when unknown).</summary>
    public Guid SenderId { get; }

    /// <summary>True when the signed-in user sent the item.</summary>
    public bool IsMine { get; }

    /// <summary>UTC creation time of the source message (default when unknown).</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>Classified attachment kind (<see cref="SharedMediaKind.Other"/> for links).</summary>
    public SharedMediaKind Kind { get; }

    /// <summary>Avatar palette index of the sender.</summary>
    public int SenderColorIndex { get; }

    /// <summary>True when the attachment is a video.</summary>
    public bool IsVideo => this.Kind == SharedMediaKind.Video;

    /// <summary>True when the tile shows the generic image placeholder (no thumbnail yet and not a video).</summary>
    public bool ShowImagePlaceholder => !this.HasThumbnail && !this.IsVideo && !this.IsUndecodable;

    /// <summary>Formatted timestamp.</summary>
    public string TimestampText { get; }

    /// <summary>True when the item is an image.</summary>
    public bool IsImage { get; }

    /// <summary>File-type palette index (<c>0 = PDF, 1 = DOC, 2 = TXT, 3 = XLS, 4 = Video, 5 = Archive, 6 = Generic</c>).</summary>
    public int FileBadgeKind { get; }

    /// <summary>Short uppercase badge text rendered inside the file-type icon.</summary>
    public string FileBadgeText { get; }

    /// <summary>True when decoded thumbnail bytes are available for rendering.</summary>
    public bool HasThumbnail => this.ThumbnailBytes is { Length: > 0 } && !this.IsUndecodable;

    /// <summary>True when the image bytes cannot be decoded; the tile then shows as a file.</summary>
    public bool IsUndecodable => this.IsImage && UndecodableImages.Contains(this.ThumbnailBytes);

    /// <summary>Decoded image thumbnail bytes when loaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail))]
    [NotifyPropertyChangedFor(nameof(ShowImagePlaceholder))]
    [NotifyPropertyChangedFor(nameof(IsUndecodable))]
    [NotifyPropertyChangedFor(nameof(CanCopy))]
    public partial byte[]? ThumbnailBytes { get; set; }

    /// <summary>True while the row is checked in the panel's multi-select mode.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Stable identity of the row across <c>Rebuild</c>, which re-creates entries.</summary>
    public (Guid MessageId, Guid ObjectId, string Link) SelectionKey
        => (this.MessageId, this.ObjectId, this.IsLink ? this.FileName : string.Empty);

    [RelayCommand]
    private void ToggleSelection()
    {
        this.IsSelected = !this.IsSelected;
        _actions.SelectionToggled?.Invoke(this);
    }

    /// <summary>Called by the tile when the image bytes could not be decoded.</summary>
    [RelayCommand]
    private void ImageDecodeFailed()
    {
        this.OnPropertyChanged(nameof(this.IsUndecodable));
        this.OnPropertyChanged(nameof(this.HasThumbnail));
        this.OnPropertyChanged(nameof(this.ShowImagePlaceholder));
        this.OnPropertyChanged(nameof(this.CanCopy));
    }

    [RelayCommand]
    private void JumpToMessage() => _actions.JumpToMessage(this.MessageId);

    [RelayCommand]
    private void OpenExternalLink()
    {
        if (this.IsLink && _actions.OpenExternalLink is { } open)
        {
            open(this.FileName);
            return;
        }

        _actions.JumpToMessage(this.MessageId);
    }

    [RelayCommand]
    private void OpenItem()
    {
        if (this.IsImage && !this.IsUndecodable && _actions.OpenImagePreview is { } preview)
        {
            preview(this.MessageId);
            return;
        }

        _actions.JumpToMessage(this.MessageId);
    }

    [RelayCommand]
    private Task DownloadAsync() // Guarded in the body, not via CanExecute, so the row button stays enabled for its context menu.
        => this.TryDownloadAsync();

    /// <summary>Downloads the attachment unless the room blocks sharing; false when it failed.</summary>
    internal Task<bool> TryDownloadAsync()
        => this.CanDownload ? _actions.Download(this.ObjectId, this.FileName) : Task.FromResult(true);

    [RelayCommand]
    private Task CopyAsync()
    {
        if (!this.CanCopy || _actions.Items is not { } items)
        {
            return Task.CompletedTask;
        }

        return this.IsLink
            ? items.CopyText!(this.FileName)
            : items.CopyImage!(this.MessageId);
    }

    [RelayCommand]
    private void Forward()
    {
        if (this.CanForward)
        {
            _actions.Items!.Forward!(this.MessageId);
        }
    }

    [RelayCommand]
    private Task SaveToDeviceAsync()
    {
        if (!this.CanSaveToDevice || _actions.Items is not { } items)
        {
            return Task.CompletedTask;
        }

        return items.SaveToDevice!(this.MessageId, this.ObjectId, this.FileName, this.IsImage ? this.ThumbnailBytes : null);
    }

    [RelayCommand]
    private void DeleteForMe()
    {
        if (this.CanDeleteForMe)
        {
            _actions.Items!.DeleteForMe!(this.MessageId);
        }
    }
}
