// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Text;

namespace Nx.UI.Core.Models;

/// <summary>
/// Metadata and preview summary for a message image or file attachment.
/// </summary>
public sealed record ChatAttachmentPreview
{
    /// <summary>S3-backed object identifier, or <see cref="Guid.Empty"/> for inline/local previews.</summary>
    public Guid ObjectId { get; init; }

    /// <summary>Display file name of the attachment.</summary>
    public required string FileName { get; init; }

    /// <summary>MIME content type.</summary>
    public string ContentType { get; init; } = string.Empty;

    /// <summary>Raw file byte size.</summary>
    public long SizeBytes { get; init; }

    /// <summary>Formatted human-readable file size label.</summary>
    public required string FileSizeLabel { get; init; }

    /// <summary>Preview card title shown when media preview is loaded.</summary>
    public required string PreviewTitle { get; init; }

    /// <summary>Preview card description shown when media preview is loaded.</summary>
    public required string PreviewSummary { get; init; }

    /// <summary>True when the attachment represents an image preview.</summary>
    public bool IsImage { get; init; } = true;

    /// <summary>True when the attachment is a video (<c>video/*</c> or a known video file extension).</summary>
    public bool IsVideo { get; init; }

    /// <summary>
    /// Client-side pre-check for the chat attachment size cap. It mirrors the server cap (50 MB); the server stays the authority.
    /// </summary>
    public const long MaxChatAttachmentBytes = 50L * 1024L * 1024L;

    /// <summary>Decoded image bytes when loaded from cache or S3.</summary>
    public byte[]? ImageBytes { get; init; }

    /// <summary>Optional image pixel width.</summary>
    public int ImageWidth { get; init; }

    /// <summary>Optional image pixel height.</summary>
    public int ImageHeight { get; init; }

    /// <summary>Creates a <see cref="ChatAttachmentPreview"/> with derived image/size/summary metadata.</summary>
    public static ChatAttachmentPreview Create(
        Guid objectId,
        string fileName,
        string contentType,
        long sizeBytes,
        byte[]? imageBytes = null,
        int imageWidth = 0,
        int imageHeight = 0)
    {
        string safeContentType = contentType ?? string.Empty;
        bool isImage = safeContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        string safeFileName = string.IsNullOrWhiteSpace(fileName) ? "attachment" : fileName;
        bool isVideo = !isImage && IsVideoAttachment(safeContentType, safeFileName);
        string sizeLabel = StorageSizeFormatter.FormatBytes(sizeBytes);

        return new ChatAttachmentPreview
        {
            ObjectId = objectId,
            FileName = safeFileName,
            ContentType = safeContentType,
            SizeBytes = sizeBytes,
            FileSizeLabel = sizeLabel,
            PreviewTitle = safeFileName,
            PreviewSummary = isImage
                ? sizeLabel
                : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{safeContentType} · {sizeLabel}"),
            IsImage = isImage,
            IsVideo = isVideo,
            ImageBytes = imageBytes,
            ImageWidth = imageWidth,
            ImageHeight = imageHeight,
        };
    }

    /// <summary>True for <c>video/*</c> content types and for <c>.mp4</c>, <c>.mov</c>, <c>.webm</c> and <c>.mkv</c> file names.</summary>
    public static bool IsVideoAttachment(string? contentType, string? fileName)
    {
        if (contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        string extension = System.IO.Path.GetExtension(fileName ?? string.Empty);
        return extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mov", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".webm", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase);
    }
}
