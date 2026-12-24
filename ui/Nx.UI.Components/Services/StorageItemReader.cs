// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Nx.UI.Core.Models;

namespace Nx.UI.Components.Services;

/// <summary>
/// Reads the storage items that were picked, pasted or dropped. A file above
/// <see cref="ChatAttachmentPreview.MaxChatAttachmentBytes"/> is never held in memory.
/// </summary>
public static class StorageItemReader
{
    /// <summary>Reads pasted or dropped items: a picture that cannot be decoded is refused.</summary>
    public static async Task<IReadOnlyList<PickedMediaFile>> ReadForAttachingAsync(IReadOnlyList<IStorageItem> items, CancellationToken ct)
        => await ReadAsync(items, preferImage: false, DecodedSize, ct).ConfigureAwait(false);

    /// <summary>Reads <paramref name="items"/> in order.</summary>
    /// <param name="items">Files and folders.</param>
    /// <param name="preferImage">A file of an unknown type is taken for a picture.</param>
    /// <param name="imageSize">The pixel size of a picture, or <see langword="null"/> to refuse it as unreadable.</param>
    /// <param name="ct">Cancels the read.</param>
    public static async Task<AttachmentBatch> ReadAsync(
        IReadOnlyList<IStorageItem> items,
        bool preferImage,
        Func<byte[], PixelSize?> imageSize,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(imageSize);

        List<PickedMediaFile> files = new(items.Count);
        AttachmentRefusals refusals = AttachmentRefusals.None;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not IStorageFile file)
            {
                refusals |= AttachmentRefusals.Folder;
                continue;
            }

            try
            {
                StorageItemProperties properties = await file.GetBasicPropertiesAsync().ConfigureAwait(false);
                byte[]? bytes = null;
                if (properties.Size is not { } size || size <= ChatAttachmentPreview.MaxChatAttachmentBytes)
                {
                    Stream stream = await file.OpenReadAsync().ConfigureAwait(false);
                    await using (stream.ConfigureAwait(false))
                    {
                        bytes = await BoundedStreamReader.ReadAsync(stream, properties.Size, ChatAttachmentPreview.MaxChatAttachmentBytes, ct).ConfigureAwait(false);
                    }
                }

                if (bytes is null)
                {
                    refusals |= AttachmentRefusals.TooLarge;
                    continue;
                }

                string contentType = ContentTypeOf(file.Name, preferImage);
                PixelSize pixels = default;
                if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    if (imageSize(bytes) is not { } read)
                    {
                        refusals |= AttachmentRefusals.Unreadable;
                        continue;
                    }

                    pixels = read;
                }

                files.Add(new PickedMediaFile
                {
                    FileName = file.Name,
                    ContentType = contentType,
                    Data = bytes,
                    ImageWidth = pixels.Width,
                    ImageHeight = pixels.Height,
                });
            }
            catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or ArgumentException
                                       or InvalidOperationException
                                       or NotSupportedException
                                       or ExternalException)
            {
                refusals |= AttachmentRefusals.Unreadable;
            }
        }

        return new AttachmentBatch(files, refusals);
    }

    private static PixelSize? DecodedSize(byte[] bytes)
    {
        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            using Bitmap bitmap = new(stream);
            return bitmap.PixelSize;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string ContentTypeOf(string fileName, bool preferImage)
        => Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            ".pdf" => "application/pdf",
            ".txt" => "text/plain",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".zip" => "application/zip",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            _ => preferImage ? "image/png" : "application/octet-stream",
        };
}
