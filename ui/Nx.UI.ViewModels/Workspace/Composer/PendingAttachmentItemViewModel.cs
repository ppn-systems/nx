// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Messages;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Queued image or file attachment staged in the composer tray prior to sending.
/// </summary>
public sealed partial class PendingAttachmentItemViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="PendingAttachmentItemViewModel"/>.</summary>
    public PendingAttachmentItemViewModel(
        ChatAttachmentPreview preview,
        PickedMediaFile? file,
        Action<Guid> onRemove)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(onRemove);

        this.ItemId = Guid.CreateVersion7();
        this.Preview = preview;
        this.File = file;
        this.FileName = preview.FileName;
        this.IsImage = preview.IsImage;
        this.ThumbnailBytes = preview.ImageBytes;
        string ext = Path.GetExtension(preview.FileName).TrimStart('.').ToUpperInvariant();
        this.FileBadgeText = string.IsNullOrWhiteSpace(ext) ? "FILE" : (ext.Length > 4 ? ext[..4] : ext);
        this.FileBadgeKind = ext switch
        {
            "PDF" => 0,
            "DOC" or "DOCX" => 1,
            "TXT" or "MD" or "LOG" => 2,
            "XLS" or "XLSX" or "CSV" => 3,
            "MP4" or "MOV" or "MKV" or "WEBM" => 4,
            "ZIP" or "RAR" or "7Z" => 5,
            _ => 6,
        };
        this.RemoveCommand = new RelayCommand(() => onRemove(this.ItemId));
    }

    /// <summary>Unique staged item identifier.</summary>
    public Guid ItemId { get; }

    /// <summary>Attachment preview metadata.</summary>
    public ChatAttachmentPreview Preview { get; }

    /// <summary>Underlying raw media file bytes when available for upload.</summary>
    public PickedMediaFile? File { get; }

    /// <summary>File name.</summary>
    public string FileName { get; }

    /// <summary>True when this staged attachment is an image.</summary>
    public bool IsImage { get; }

    /// <summary>Preview thumbnail bytes when available.</summary>
    public byte[]? ThumbnailBytes { get; }

    /// <summary>True when <see cref="ThumbnailBytes"/> holds a picture to show.</summary>
    public bool HasThumbnail => this.ThumbnailBytes is { Length: > 0 } && !this.IsUndecodable;

    /// <summary>True when the tile shows only the file badge: there is no picture and none has failed.</summary>
    public bool ShowFileBadge => !this.HasThumbnail && !this.IsUndecodable;

    /// <summary>True when the image bytes cannot be decoded; the tile then shows as a file.</summary>
    public bool IsUndecodable => this.IsImage && UndecodableImages.Contains(this.ThumbnailBytes);

    /// <summary>File badge palette index (<c>0..6</c>).</summary>
    public int FileBadgeKind { get; }

    /// <summary>Short uppercase badge label.</summary>
    public string FileBadgeText { get; }

    /// <summary>Removes this staged item from the composer queue.</summary>
    public IRelayCommand RemoveCommand { get; }

    /// <summary>Called by the tile when the image bytes could not be decoded.</summary>
    [RelayCommand]
    private void ImageDecodeFailed()
    {
        this.OnPropertyChanged(nameof(this.IsUndecodable));
        this.OnPropertyChanged(nameof(this.HasThumbnail));
        this.OnPropertyChanged(nameof(this.ShowFileBadge));
    }
}
