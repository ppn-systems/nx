// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>
/// Thumbnail and metadata entry inside the Zalo-style Photo Viewer filmstrip.
/// </summary>
public sealed partial class PhotoFilmstripItemViewModel : ObservableObject
{
    private Func<CancellationToken, Task<byte[]?>>? _readBytes;

    /// <summary>Initializes a new <see cref="PhotoFilmstripItemViewModel"/>.</summary>
    public PhotoFilmstripItemViewModel(
        Guid messageId,
        Guid objectId,
        string fileName,
        string senderName,
        string senderInitials,
        int senderColorIndex,
        string dateGroupKey,
        string dateGroupHeader,
        string sentTimestampText,
        byte[]? imageBytes,
        int likeCount,
        bool likedByMe,
        Action<Guid> onSelect)
    {
        ArgumentNullException.ThrowIfNull(onSelect);
        this.MessageId = messageId;
        this.ObjectId = objectId;
        this.FileName = fileName;
        this.SenderName = senderName;
        this.SenderInitials = senderInitials;
        this.SenderColorIndex = senderColorIndex;
        this.DateGroupKey = dateGroupKey;
        this.DateGroupHeader = dateGroupHeader;
        this.SentTimestampText = sentTimestampText;
        this.ImageBytes = imageBytes;
        this.LikeCount = likeCount;
        this.LikedByMe = likedByMe;
        this.SelectCommand = new RelayCommand(() => onSelect(this.MessageId));
    }

    /// <summary>Source message identifier.</summary>
    public Guid MessageId { get; }

    /// <summary>S3 storage object identifier.</summary>
    public Guid ObjectId { get; }

    /// <summary>Image file name.</summary>
    public string FileName { get; }

    /// <summary>Sender display name.</summary>
    public string SenderName { get; }

    /// <summary>Sender avatar initials.</summary>
    public string SenderInitials { get; }

    /// <summary>Sender avatar palette index.</summary>
    public int SenderColorIndex { get; }

    /// <summary>Sortable date grouping key (<c>yyyy-MM-dd</c>).</summary>
    public string DateGroupKey { get; }

    /// <summary>Localized date section header displayed in the filmstrip.</summary>
    public string DateGroupHeader { get; }

    /// <summary>Formatted bottom-bar timestamp (e.g. <c>14:28 Yesterday</c>).</summary>
    public string SentTimestampText { get; }

    // Its place in the room's order, to tell a picture the server no longer has from one outside the loaded page.
    internal long RoomSeq { get; init; }

    // When its message expires, in a disappearing room.
    internal DateTimeOffset? ExpiresAtUtc { get; set; }

    // Recalled, removed, expired or of a room that is gone: nothing is done with it any more.
    internal bool IsWithdrawn { get; set; }

    /// <summary>What stands in place of a picture an administrator removed; <see langword="null"/> while it is there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRemoved))]
    [NotifyPropertyChangedFor(nameof(PlaceholderText))]
    public partial string? RemovedText { get; private set; }

    /// <summary>True when an administrator removed the picture.</summary>
    public bool IsRemoved => this.RemovedText is not null;

    /// <summary>What names the entry while it has no picture to show.</summary>
    public string PlaceholderText => this.RemovedText ?? this.FileName;

    // The picture is dropped from the entry, and nothing is read or done with it from now on.
    internal void ShowRemoved(string notice)
    {
        this.IsWithdrawn = true;
        this.RemovedText = notice;
        this.ReadBytes = null;
        this.HasReadPicture = false;
        this.ImageBytes = null;
    }

    /// <summary>Decoded image bytes when loaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImageBytes))]
    [NotifyPropertyChangedFor(nameof(HasThumbnail))]
    public partial byte[]? ImageBytes { get; set; }

    /// <summary>True when <see cref="ImageBytes"/> is available for display.</summary>
    public bool HasImageBytes => this.ImageBytes is { Length: > 0 };

    /// <summary>Reads the picture from this device for a tile that has no <see cref="ImageBytes"/>.</summary>
    public Func<CancellationToken, Task<byte[]?>>? ReadBytes
    {
        get => _readBytes;
        internal set => this.SetProperty(ref _readBytes, value);
    }

    /// <summary>True when the tile drew a picture it read itself; its bytes are not kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail))]
    public partial bool HasReadPicture { get; set; }

    /// <summary>True when there is a picture to draw in the tile: bytes that can be decoded, or one already read.</summary>
    public bool HasThumbnail => this.HasReadPicture || (this.HasImageBytes && !UndecodableImages.Contains(this.ImageBytes));

    /// <summary>Called by the tile when the image bytes could not be decoded.</summary>
    [RelayCommand]
    private void ImageDecodeFailed() => this.OnPropertyChanged(nameof(this.HasThumbnail));

    /// <summary>True when this thumbnail is the currently viewed photo.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Total quick-like count on this photo message.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLikes))]
    public partial int LikeCount { get; set; }

    /// <summary>True when at least one like reaction exists.</summary>
    public bool HasLikes => this.LikeCount > 0;

    /// <summary>True when the signed-in user liked this photo.</summary>
    [ObservableProperty]
    public partial bool LikedByMe { get; set; }

    /// <summary>Selects this photo in the viewer.</summary>
    public IRelayCommand SelectCommand { get; }
}
