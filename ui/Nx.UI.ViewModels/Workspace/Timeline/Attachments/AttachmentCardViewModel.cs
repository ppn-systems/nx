// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Timeline.Attachments;

/// <summary>
/// Changing state of one attachment card: preview, local copies and video opening. It outlives the message row, so a
/// row that is rebuilt keeps a running video download.
/// </summary>
public sealed partial class AttachmentCardViewModel : ObservableObject
{
    private readonly Func<Guid, Task<byte[]?>>? _download;
    private readonly IVideoPlaybackService? _playback;
    private readonly Func<Guid, bool>? _isCachedLocally;
    private PropertyChangedEventHandler? _relay;

    /// <summary>Creates the card state and reads the local cache once.</summary>
    public AttachmentCardViewModel(
        Guid objectId,
        string fileName,
        TimelineLabels labels,
        Func<Guid, Task<byte[]?>>? download = null,
        IVideoPlaybackService? playback = null,
        Func<Guid, bool>? isCachedLocally = null)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(labels);
        this.ObjectId = objectId;
        this.FileName = fileName;
        this.Labels = labels;
        _download = download;
        _playback = playback;
        _isCachedLocally = isCachedLocally;
        this.RefreshCachedState();
    }

    /// <summary>Storage object id of the attachment.</summary>
    public Guid ObjectId { get; }

    /// <summary>File name of the attachment.</summary>
    public string FileName { get; }

    /// <summary>Localized texts of the status line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    public partial TimelineLabels Labels { get; set; }

    /// <summary>True when the preview is loaded and expanded.</summary>
    [ObservableProperty]
    public partial bool IsAttachmentPreviewLoaded { get; set; }

    /// <summary>Local path when the attachment has been saved to disk.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAttachmentSavedLocally))]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    [NotifyPropertyChangedFor(nameof(IsStorageStateRoutine))]
    public partial string? LocalSavedPath { get; set; }

    /// <summary>True when the bytes are in the local media cache.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    [NotifyPropertyChangedFor(nameof(IsStorageStateRoutine))]
    public partial bool IsAttachmentCachedOnDevice { get; set; }

    /// <summary>True while the video is downloading before it is handed to the OS player.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    [NotifyPropertyChangedFor(nameof(IsStorageStateRoutine))]
    public partial bool IsVideoOpening { get; set; }

    /// <summary>True when the last attempt to open the video failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    [NotifyPropertyChangedFor(nameof(IsStorageStateRoutine))]
    public partial bool VideoOpenFailed { get; set; }

    /// <summary>True when the download of the picture failed and no bytes have come since.</summary>
    [ObservableProperty]
    public partial bool IsPictureFailed { get; set; }

    /// <summary>True when there is nothing to say about where the file is: it is on the server, as every file is.</summary>
    public bool IsStorageStateRoutine => !this.IsVideoOpening && !this.VideoOpenFailed
        && !this.IsAttachmentSavedLocally && !this.IsAttachmentCachedOnDevice;

    /// <summary>True when the attachment has been saved on this device.</summary>
    public bool IsAttachmentSavedLocally => !string.IsNullOrWhiteSpace(this.LocalSavedPath);

    /// <summary>Localized availability text of the card.</summary>
    public string AttachmentStorageStatusText => this.IsVideoOpening
        ? this.Labels.VideoOpening
        : this.VideoOpenFailed
            ? this.Labels.VideoFailed
            : this.IsAttachmentSavedLocally || this.IsAttachmentCachedOnDevice ? this.Labels.AttachmentOnDevice : this.Labels.AttachmentOnCloud;

    /// <summary>True when this card can open its video itself.</summary>
    public bool CanOpenVideo => _download is not null && _playback is not null && this.ObjectId != Guid.Empty;

    /// <summary>Reads the local cache again; call it only when the bytes may have arrived.</summary>
    public void RefreshCachedState()
    {
        if (this.ObjectId != Guid.Empty && _isCachedLocally?.Invoke(this.ObjectId) == true)
        {
            this.IsAttachmentCachedOnDevice = true;
        }
    }

    /// <summary>
    /// Downloads the video and opens it. <see langword="false"/> means the platform cannot launch files and the caller
    /// should offer to save it instead.
    /// </summary>
    /// <param name="isWithheld">Asked before and after the download: true means the video must not leave the app.</param>
    public async Task<bool> TryOpenVideoAsync(Func<bool> isWithheld)
    {
        ArgumentNullException.ThrowIfNull(isWithheld);
        if (this.IsVideoOpening || isWithheld())
        {
            return true;
        }

        this.VideoOpenFailed = false;
        this.IsVideoOpening = true;
        try
        {
            byte[]? bytes = await _download!(this.ObjectId).ConfigureAwait(true);
            if (bytes is not { Length: > 0 })
            {
                this.VideoOpenFailed = true;
                return true;
            }

            this.RefreshCachedState();
            if (isWithheld())
            {
                return true;
            }

            return await _playback!.OpenAsync(this.ObjectId, this.FileName, bytes).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.VideoOpenFailed = true;
            return true;
        }
        finally
        {
            this.IsVideoOpening = false;
        }
    }

    // Only the newest row of a message listens; the replaced one is dropped.
    internal void RelayTo(PropertyChangedEventHandler relay)
    {
        this.PropertyChanged -= _relay;
        _relay = relay;
        this.PropertyChanged += _relay;
    }
}
