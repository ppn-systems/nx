// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>
/// Presentation row for a shared photo, video, file, or link inside the conversation details drawer.
/// </summary>
public sealed partial class SharedMediaEntryViewModel : ObservableObject
{
    private readonly Action<Guid> _onJumpToMessage;
    private readonly Action<Guid>? _onOpenImagePreview;
    private readonly Action<string>? _onOpenExternalLink;
    private readonly Func<Guid, string, Task<bool>> _onDownload;
    private readonly Func<bool>? _isSharingBlocked;
    private readonly SharedMediaItemActions? _actions;
    private readonly Action<SharedMediaEntryViewModel>? _onSelectionToggled;

    /// <summary>Initializes a new <see cref="SharedMediaEntryViewModel"/>.</summary>
    public SharedMediaEntryViewModel(
        Guid messageId,
        Guid objectId,
        string fileName,
        string sizeLabel,
        string senderName,
        string timestampText,
        bool isImage,
        byte[]? thumbnailBytes,
        Action<Guid> onJumpToMessage,
        Func<Guid, string, Task<bool>> onDownload,
        Action<Guid>? onOpenImagePreview = null,
        Action<string>? onOpenExternalLink = null,
        Func<bool>? isSharingBlocked = null,
        Guid senderId = default,
        bool isMine = false,
        DateTimeOffset createdAtUtc = default,
        SharedMediaKind kind = SharedMediaKind.Other,
        int senderColorIndex = 0,
        SharedMediaItemActions? actions = null,
        bool isLink = false,
        Action<SharedMediaEntryViewModel>? onSelectionToggled = null)
    {
        this.MessageId = messageId;
        this.ObjectId = objectId;
        this.FileName = fileName;
        this.SizeLabel = sizeLabel;
        this.SenderName = senderName;
        this.TimestampText = timestampText;
        this.IsImage = isImage;
        this.ThumbnailBytes = thumbnailBytes;
        (int badgeKind, string badgeText) = FileBadgeClassifier.Classify(fileName, isImage);
        this.FileBadgeKind = badgeKind;
        this.FileBadgeText = badgeText;
        _onJumpToMessage = onJumpToMessage;
        _onDownload = onDownload;
        _onOpenImagePreview = onOpenImagePreview;
        _onOpenExternalLink = onOpenExternalLink;
        _isSharingBlocked = isSharingBlocked;
        this.SenderId = senderId;
        this.IsMine = isMine;
        this.CreatedAtUtc = createdAtUtc;
        this.Kind = kind;
        this.SenderColorIndex = senderColorIndex;
        _actions = actions;
        this.IsLink = isLink;
        _onSelectionToggled = onSelectionToggled;
    }

    private bool Blocked => _isSharingBlocked?.Invoke() ?? false;

    /// <summary>False while the active room blocks sharing, hiding the download button (the download choke point refuses as well).</summary>
    public bool CanDownload => !this.Blocked;

    /// <summary>Row opacity: dimmed while the room blocks sharing (the row stays hittable so its context menu still opens).</summary>
    public double FileRowOpacity => this.CanDownload ? 1.0 : 0.5;

    /// <summary>True when the row is a link extracted from a message body.</summary>
    public bool IsLink { get; }

    /// <summary>Localization for the context-menu labels (null when no item actions are wired).</summary>
    public LocalizationService? L => _actions?.Localization;

    /// <summary>True when Copy is available (link URL or image) and the room does not block sharing.</summary>
    public bool CanCopy => !this.Blocked
        && !this.IsUndecodable
        && (this.IsLink ? _actions?.CopyText is not null : this.Kind == SharedMediaKind.Image && _actions?.CopyImage is not null);

    /// <summary>True when Forward is available and the room does not block sharing.</summary>
    public bool CanForward => !this.Blocked && _actions?.Forward is not null;

    /// <summary>True when Save to device is available (attachments only) and the room does not block sharing.</summary>
    public bool CanSaveToDevice => !this.Blocked && !this.IsLink && _actions?.SaveToDevice is not null;

    /// <summary>True when the attachment can be downloaded (attachments only) and the room does not block sharing.</summary>
    public bool CanDownloadAttachment => !this.IsLink && this.CanDownload;

    /// <summary>True when the source message can be jumped to (never gated by sharing).</summary>
    public bool CanJumpToMessage => _onJumpToMessage is not null;

    /// <summary>True when Delete for me is available (never gated by sharing).</summary>
    public bool CanDeleteForMe => _actions?.DeleteForMe is not null;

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
        _onSelectionToggled?.Invoke(this);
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
    private void JumpToMessage() => _onJumpToMessage(this.MessageId);

    [RelayCommand]
    private void OpenExternalLink()
    {
        if (_onOpenExternalLink is not null)
        {
            _onOpenExternalLink(this.FileName);
            return;
        }

        _onJumpToMessage(this.MessageId);
    }

    [RelayCommand]
    private void OpenItem()
    {
        if (this.IsImage && !this.IsUndecodable && _onOpenImagePreview is not null)
        {
            _onOpenImagePreview(this.MessageId);
            return;
        }

        _onJumpToMessage(this.MessageId);
    }

    [RelayCommand]
    private Task DownloadAsync() // Guarded in the body, not via CanExecute, so the row button stays enabled for its context menu.
        => this.TryDownloadAsync();

    /// <summary>Downloads the attachment unless the room blocks sharing; false when it failed.</summary>
    internal Task<bool> TryDownloadAsync()
        => this.CanDownload ? _onDownload(this.ObjectId, this.FileName) : Task.FromResult(true);

    [RelayCommand]
    private Task CopyAsync()
    {
        if (!this.CanCopy || _actions is null)
        {
            return Task.CompletedTask;
        }

        return this.IsLink
            ? _actions.CopyText!(this.FileName)
            : _actions.CopyImage!(this.MessageId);
    }

    [RelayCommand]
    private void Forward()
    {
        if (this.CanForward)
        {
            _actions!.Forward!(this.MessageId);
        }
    }

    [RelayCommand]
    private Task SaveToDeviceAsync()
    {
        if (!this.CanSaveToDevice || _actions is null)
        {
            return Task.CompletedTask;
        }

        return _actions.SaveToDevice!(this.MessageId, this.ObjectId, this.FileName, this.IsImage ? this.ThumbnailBytes : null);
    }

    [RelayCommand]
    private void DeleteForMe()
    {
        if (this.CanDeleteForMe)
        {
            _actions!.DeleteForMe!(this.MessageId);
        }
    }
}
