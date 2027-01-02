// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>
/// Presentation ViewModel for the dark Zalo-style Photo Viewer with zoom, rotation,
/// date-grouped right filmstrip, quick-like, forward/share, copy, and download.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "A SemaphoreSlim and a CancellationTokenSource whose wait handles are never taken hold nothing to release.")]
public sealed partial class PhotoViewerViewModel : ObservableObject
{
    private readonly SemaphoreSlim _reads = new(4);
    // Cancelled when the pictures of the viewer go: a read still waiting for its turn is then not made.
    private CancellationTokenSource _listed = new();
    private readonly LocalizationService _loc;
    private readonly Func<PhotoFilmstripItemViewModel, Task<byte[]?>> _downloadBytesAsync;
    private readonly Func<PhotoFilmstripItemViewModel, Task<byte[]?>> _readHeldBytesAsync;
    private readonly Func<PhotoFilmstripItemViewModel, Task<(int Count, bool LikedByMe)?>> _toggleLikeAsync;
    private readonly Action<PhotoFilmstripItemViewModel> _sharePhoto;
    private readonly Func<PhotoFilmstripItemViewModel, Task> _copyImageAsync;
    private readonly Func<PhotoFilmstripItemViewModel, Task> _saveImageAsync;
    private readonly List<PhotoFilmstripItemViewModel> _photos = [];

    /// <summary>Initializes a new <see cref="PhotoViewerViewModel"/>.</summary>
    public PhotoViewerViewModel(
        LocalizationService localization,
        Func<PhotoFilmstripItemViewModel, Task<byte[]?>> downloadBytesAsync,
        Func<PhotoFilmstripItemViewModel, Task<byte[]?>> readHeldBytesAsync,
        Func<PhotoFilmstripItemViewModel, Task<(int Count, bool LikedByMe)?>> toggleLikeAsync,
        Action<PhotoFilmstripItemViewModel> sharePhoto,
        Func<PhotoFilmstripItemViewModel, Task> copyImageAsync,
        Func<PhotoFilmstripItemViewModel, Task> saveImageAsync)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(downloadBytesAsync);
        ArgumentNullException.ThrowIfNull(readHeldBytesAsync);
        ArgumentNullException.ThrowIfNull(toggleLikeAsync);
        ArgumentNullException.ThrowIfNull(sharePhoto);
        ArgumentNullException.ThrowIfNull(copyImageAsync);
        ArgumentNullException.ThrowIfNull(saveImageAsync);

        _loc = localization;
        _downloadBytesAsync = downloadBytesAsync;
        _readHeldBytesAsync = readHeldBytesAsync;
        _toggleLikeAsync = toggleLikeAsync;
        _sharePhoto = sharePhoto;
        _copyImageAsync = copyImageAsync;
        _saveImageAsync = saveImageAsync;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>What became of the last save or copy; shown inside the viewer, which may be a window of its own.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Date-grouped thumbnails shown in the right filmstrip sidebar.</summary>
    public ObservableRangeList<PhotoDateGroupViewModel> DateGroups { get; } = [];

    /// <summary>Flat chronological list of all photos in the active conversation.</summary>
    public IReadOnlyList<PhotoFilmstripItemViewModel> AllPhotos => _photos;

    /// <summary>True when the Photo Viewer is currently open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmbeddedOverlayVisible))]
    public partial bool IsOpen { get; set; }

    /// <summary>True when the viewed room blocks sharing: Share, Copy and Save are hidden.</summary>
    [ObservableProperty]
    public partial bool IsSharingBlocked { get; set; }

    /// <summary>False in a room the viewed pictures are only read from: Like is disabled.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleLikeCommand))]
    public partial bool CanLike { get; set; } = true;

    /// <summary>False when the viewed pictures may not go on to another room: Share is hidden.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SharePhotoCommand))]
    public partial bool CanForward { get; set; } = true;

    /// <summary>True when only a picture this device holds may be saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial bool SavesHeldOnly { get; set; }

    /// <summary>False when the selected picture may not be saved: Save is hidden.</summary>
    public bool CanSave => !this.SavesHeldOnly || this.SelectedPhoto is { HasImageBytes: true };

    /// <summary>True on Desktop when hosted inside a dedicated <c>PhotoViewerWindow</c> instead of an embedded overlay.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmbeddedOverlayVisible))]
    public partial bool UseExternalWindow { get; set; }

    /// <summary>True when the inline embedded Photo Viewer overlay should be visible inside <c>WorkspaceView</c>.</summary>
    public bool IsEmbeddedOverlayVisible => this.IsOpen && !this.UseExternalWindow;

    /// <summary>Active conversation title shown in the viewer header bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    public partial string RoomTitle { get; set; } = string.Empty;

    /// <summary>Localized window title.</summary>
    public string WindowTitle => _loc.Format(nameof(LocalizationService.PhotoViewerWindowTitleFormat), this.RoomTitle);

    /// <summary>Currently displayed photo entry.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial PhotoFilmstripItemViewModel? SelectedPhoto { get; set; }

    /// <summary>Current image zoom factor (<c>0.25..4.0</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomPercentageText))]
    public partial double ZoomScale { get; set; } = 1.0;

    /// <summary>Formatted zoom percentage (e.g. <c>100%</c>).</summary>
    public string ZoomPercentageText => string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(this.ZoomScale * 100.0)}%");

    /// <summary>Current clockwise rotation angle in degrees (<c>0, 90, 180, 270</c>).</summary>
    [ObservableProperty]
    public partial double RotationDegrees { get; set; }

    /// <summary>True when the right thumbnail filmstrip sidebar is expanded.</summary>
    [ObservableProperty]
    public partial bool IsFilmstripVisible { get; set; } = true;

    /// <summary>True when an earlier photo exists before the active photo.</summary>
    [ObservableProperty]
    public partial bool CanGoPrevious { get; set; }

    /// <summary>True when a newer photo exists after the active photo.</summary>
    [ObservableProperty]
    public partial bool CanGoNext { get; set; }

    /// <summary>True when the conversation gallery contains two or more photos.</summary>
    public bool HasMultiplePhotos => _photos.Count > 1;

    /// <summary>Formatted position label (e.g. <c>2 / 5</c>).</summary>
    [ObservableProperty]
    public partial string PositionText { get; set; } = string.Empty;

    partial void OnSelectedPhotoChanged(PhotoFilmstripItemViewModel? oldValue, PhotoFilmstripItemViewModel? newValue)
    {
        oldValue?.PropertyChanged -= this.OnSelectedPictureChanged;
        newValue?.PropertyChanged += this.OnSelectedPictureChanged;
    }

    // The picture can arrive after it was selected.
    private void OnSelectedPictureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoFilmstripItemViewModel.HasImageBytes))
        {
            this.OnPropertyChanged(nameof(this.CanSave));
        }
    }

    /// <summary>Opens the viewer for a conversation's image list focused on <paramref name="initialMessageId"/>.</summary>
    public void Open(
        string roomTitle,
        List<PhotoFilmstripItemViewModel> photos,
        Guid initialMessageId)
    {
        ArgumentNullException.ThrowIfNull(photos);
        if (photos.Count == 0)
        {
            return;
        }

        this.Notice.Clear();
        this.CancelWaitingReads();
        _photos.Clear();
        _photos.AddRange(photos);
        foreach (PhotoFilmstripItemViewModel photo in photos)
        {
            if (photo.ObjectId != Guid.Empty)
            {
                photo.ReadBytes = ct => this.ReadHeldAsync(photo, ct);
            }
        }

        this.RoomTitle = roomTitle;
        this.RebuildDateGroups();

        Guid targetId = initialMessageId != Guid.Empty ? initialMessageId : _photos[^1].MessageId;
        this.SelectPhotoById(targetId);
        this.OnPropertyChanged(nameof(this.HasMultiplePhotos));
        this.IsOpen = true;
    }

    /// <summary>Selects a photo in the gallery by message identifier.</summary>
    public void SelectPhotoById(Guid messageId)
    {
        int foundIndex = -1;
        for (int i = 0; i < _photos.Count; i++)
        {
            bool match = _photos[i].MessageId == messageId;
            _photos[i].IsSelected = match;
            if (match)
            {
                foundIndex = i;
            }
        }

        if (foundIndex < 0 && _photos.Count > 0)
        {
            foundIndex = _photos.Count - 1;
            _photos[foundIndex].IsSelected = true;
        }

        if (foundIndex < 0)
        {
            this.SelectedPhoto = null;
            this.CanGoPrevious = false;
            this.CanGoNext = false;
            this.PositionText = string.Empty;
            return;
        }

        PhotoFilmstripItemViewModel target = _photos[foundIndex];
        if (!ReferenceEquals(target, this.SelectedPhoto))
        {
            this.Notice.Clear();
        }

        this.SelectedPhoto = target;
        this.ZoomScale = 1.0;
        this.RotationDegrees = 0.0;
        this.ShowPosition(foundIndex);

        if (!target.HasImageBytes && target.ObjectId != Guid.Empty)
        {
            _ = LoadAsync(target, _downloadBytesAsync);
        }

        // The neighbours are made ready from what the device has; nothing is fetched for a picture nobody asked for.
        for (int i = Math.Max(0, foundIndex - 1); i <= Math.Min(_photos.Count - 1, foundIndex + 1); i++)
        {
            if (i != foundIndex && !_photos[i].HasImageBytes && _photos[i].ObjectId != Guid.Empty)
            {
                _ = LoadAsync(_photos[i], p => this.ReadHeldAsync(p, CancellationToken.None));
            }
        }
    }

    // A closed viewer keeps no picture: the next opening builds its list again.
    partial void OnIsOpenChanged(bool value)
    {
        if (!value)
        {
            this.CancelWaitingReads();
            _photos.Clear();
            this.DateGroups.ReplaceAll([]);
            this.SelectedPhoto = null;
        }
    }

    private void CancelWaitingReads()
    {
        _listed.Cancel();
        _listed = new CancellationTokenSource();
    }

    // Takes pictures out of the viewer: the neighbour of the one shown takes its place; with none left it closes.
    internal void Withdraw(Predicate<PhotoFilmstripItemViewModel> gone)
    {
        int selected = this.FindSelectedIndex();
        int removedBefore = 0;
        int removed = 0;
        for (int i = _photos.Count - 1; i >= 0; i--)
        {
            if (!gone(_photos[i]))
            {
                continue;
            }

            _photos[i].IsWithdrawn = true;
            _photos.RemoveAt(i);
            removed++;
            removedBefore += i < selected ? 1 : 0;
        }

        if (removed == 0)
        {
            return;
        }

        this.RebuildDateGroups();
        this.OnPropertyChanged(nameof(this.HasMultiplePhotos));
        if (_photos.Count == 0)
        {
            this.SelectedPhoto = null;
            this.IsOpen = false;
        }
        else if (this.SelectedPhoto is { } shown && !_photos.Contains(shown))
        {
            this.SelectPhotoById(_photos[Math.Clamp(selected - removedBefore, 0, _photos.Count - 1)].MessageId);
        }
        else
        {
            this.ShowPosition(this.FindSelectedIndex());
        }
    }

    private void ShowPosition(int index)
    {
        this.CanGoPrevious = index > 0;
        this.CanGoNext = index < _photos.Count - 1;
        this.PositionText = string.Create(CultureInfo.InvariantCulture, $"{index + 1} / {_photos.Count}");
    }

    [RelayCommand]
    private void Close() => this.IsOpen = false;

    [RelayCommand]
    private void PreviousPhoto()
    {
        int idx = this.FindSelectedIndex();
        if (idx > 0)
        {
            this.SelectPhotoById(_photos[idx - 1].MessageId);
        }
    }

    [RelayCommand]
    private void NextPhoto()
    {
        int idx = this.FindSelectedIndex();
        if (idx >= 0 && idx + 1 < _photos.Count)
        {
            this.SelectPhotoById(_photos[idx + 1].MessageId);
        }
    }

    [RelayCommand]
    private void ZoomIn()
        => this.ZoomScale = Math.Min(4.0, Math.Round((this.ZoomScale + 0.25) * 100.0) / 100.0);

    [RelayCommand]
    private void ZoomOut()
        => this.ZoomScale = Math.Max(0.25, Math.Round((this.ZoomScale - 0.25) * 100.0) / 100.0);

    [RelayCommand]
    private void ResetZoom()
    {
        this.ZoomScale = 1.0;
        this.RotationDegrees = 0.0;
    }

    /// <summary>Toggles between 100% fit and 200% zoomed inspection on double click.</summary>
    public void ToggleDoubleTapZoom()
        => this.ZoomScale = this.ZoomScale > 1.05 ? 1.0 : 2.0;

    [RelayCommand]
    private void RotateRight()
        => this.RotationDegrees = (this.RotationDegrees + 90.0) % 360.0;

    [RelayCommand]
    private void ToggleFilmstrip()
        => this.IsFilmstripVisible = !this.IsFilmstripVisible;

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanLike))]
    private async Task ToggleLikeAsync()
    {
        if (this.SelectedPhoto is not { } photo)
        {
            return;
        }

        // Nothing is answered for a like that was not done: the picture shows what it showed.
        if (await _toggleLikeAsync(photo).ConfigureAwait(true) is { } like)
        {
            photo.LikeCount = like.Count;
            photo.LikedByMe = like.LikedByMe;
        }
    }

    [RelayCommand(CanExecute = nameof(CanForward))]
    private void SharePhoto()
    {
        if (this.SelectedPhoto is not { IsRemoved: false } photo)
        {
            return;
        }

        if (!this.UseExternalWindow)
        {
            this.IsOpen = false;
        }

        _sharePhoto(photo);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CopyImageAsync()
    {
        if (this.SelectedPhoto is not { } photo)
        {
            return;
        }

        await _copyImageAsync(photo).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveImageAsync()
    {
        // A key press runs the command whether or not it is shown.
        if (!this.CanSave || this.SelectedPhoto is not { } photo)
        {
            return;
        }

        await _saveImageAsync(photo).ConfigureAwait(true);
    }

    // The tiles and the neighbours ask together: the device is read a few at a time.
    private async Task<byte[]?> ReadHeldAsync(PhotoFilmstripItemViewModel photo, CancellationToken ct)
    {
        using CancellationTokenSource wanted = CancellationTokenSource.CreateLinkedTokenSource(ct, _listed.Token);
        await _reads.WaitAsync(wanted.Token).ConfigureAwait(true);
        try
        {
            // A turn can be handed to a waiter at the moment it is cancelled.
            wanted.Token.ThrowIfCancellationRequested();
            return await _readHeldBytesAsync(photo).ConfigureAwait(true);
        }
        finally
        {
            _ = _reads.Release();
        }
    }

    private static async Task LoadAsync(PhotoFilmstripItemViewModel photo, Func<PhotoFilmstripItemViewModel, Task<byte[]?>> load)
    {
        try
        {
            byte[]? bytes = await load(photo).ConfigureAwait(true);
            if (bytes is { Length: > 0 })
            {
                photo.ImageBytes = bytes;
            }
        }
        catch (OperationCanceledException)
        {
            // The viewer closed, or was opened again, before the read had its turn.
        }
    }

    private int FindSelectedIndex()
    {
        if (this.SelectedPhoto is null)
        {
            return -1;
        }

        for (int i = 0; i < _photos.Count; i++)
        {
            if (_photos[i].MessageId == this.SelectedPhoto.MessageId)
            {
                return i;
            }
        }

        return -1;
    }

    private void RebuildDateGroups()
    {
        List<PhotoDateGroupViewModel> groups = [];
        string? currentKey = null;
        string currentHeader = string.Empty;
        List<PhotoFilmstripItemViewModel>? bucket = null;

        for (int i = 0; i < _photos.Count; i++)
        {
            PhotoFilmstripItemViewModel item = _photos[i];
            if (!string.Equals(item.DateGroupKey, currentKey, StringComparison.Ordinal))
            {
                if (currentKey is not null && bucket is not null)
                {
                    groups.Add(new PhotoDateGroupViewModel(currentHeader, bucket));
                }

                currentKey = item.DateGroupKey;
                currentHeader = item.DateGroupHeader;
                bucket = [];
            }

            bucket!.Add(item);
        }

        if (currentKey is not null && bucket is not null)
        {
            groups.Add(new PhotoDateGroupViewModel(currentHeader, bucket));
        }

        this.DateGroups.ReplaceAll(groups);
    }
}
