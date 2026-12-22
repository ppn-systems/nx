// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Components.Services;

/// <summary>
/// <see cref="IClipboardService"/> backed by the host <see cref="TopLevel.Clipboard"/>.
/// </summary>
public sealed class ClipboardService : IClipboardService
{
    private readonly Func<Visual?> _rootProvider;

    /// <summary>Initializes a new <see cref="ClipboardService"/>.</summary>
    public ClipboardService(Visual root)
        : this(() => root ?? throw new ArgumentNullException(nameof(root)))
    {
    }

    /// <summary>Initializes a new <see cref="ClipboardService"/> with a deferred visual resolver.</summary>
    public ClipboardService(Func<Visual?> rootProvider)
    {
        ArgumentNullException.ThrowIfNull(rootProvider);
        _rootProvider = rootProvider;
    }

    /// <inheritdoc />
    public async Task<string?> GetTextAsync(CancellationToken ct = default)
    {
        _ = ct;
        Visual? root = _rootProvider();
        TopLevel? topLevel = root is null ? null : TopLevel.GetTopLevel(root);
        if (topLevel?.Clipboard is null)
        {
            return null;
        }

        return await topLevel.Clipboard.TryGetTextAsync().ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async Task SetTextAsync(string text, CancellationToken ct = default)
    {
        _ = ct;
        Visual? root = _rootProvider();
        TopLevel? topLevel = root is null ? null : TopLevel.GetTopLevel(root);
        if (topLevel?.Clipboard is null)
        {
            return;
        }

        await topLevel.Clipboard.SetTextAsync(text ?? string.Empty).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async Task SetImageAsync(byte[] imageBytes, CancellationToken ct = default)
    {
        _ = ct;
        if (imageBytes is not { Length: > 0 })
        {
            return;
        }

        Visual? root = _rootProvider();
        TopLevel? topLevel = root is null ? null : TopLevel.GetTopLevel(root);
        if (topLevel?.Clipboard is null)
        {
            return;
        }

        using Bitmap? bmp = Media.BitmapDecoder.TryDecode(imageBytes);
        if (bmp is null)
        {
            return;
        }

        try
        {
            await topLevel.Clipboard.SetBitmapAsync(bmp).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                   or NotSupportedException
                                   or System.Runtime.InteropServices.ExternalException)
        {
            // Headless or restricted platforms may disallow bitmap clipboard writes.
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PickedMediaFile>> GetMediaFilesAsync(CancellationToken ct = default)
    {
        Visual? root = _rootProvider();
        TopLevel? topLevel = root is null ? null : TopLevel.GetTopLevel(root);
        if (topLevel?.Clipboard is null)
        {
            return [];
        }

        IStorageItem[]? storageItems = await topLevel.Clipboard.TryGetFilesAsync().ConfigureAwait(true);
        if (storageItems is { Length: > 0 })
        {
            List<PickedMediaFile> files = [];
            for (int i = 0; i < storageItems.Length; i++)
            {
                if (storageItems[i] is IStorageFile storageFile)
                {
                    PickedMediaFile? read = await ReadClipboardStorageFileAsync(storageFile, ct).ConfigureAwait(true);
                    if (read is not null)
                    {
                        files.Add(read);
                    }
                }
            }

            if (files.Count > 0)
            {
                return files;
            }
        }

        Bitmap? bitmap = await topLevel.Clipboard.TryGetBitmapAsync().ConfigureAwait(true);
        if (bitmap is not null)
        {
            using (bitmap)
            {
                using MemoryStream ms = new();
                bitmap.Save(ms, new PngBitmapEncoderOptions());
                string fileName = string.Create(
                    CultureInfo.InvariantCulture,
                    $"clipboard-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.png");
                return
                [
                    new PickedMediaFile
                    {
                        FileName = fileName,
                        ContentType = "image/png",
                        Data = ms.ToArray(),
                        ImageWidth = bitmap.PixelSize.Width,
                        ImageHeight = bitmap.PixelSize.Height,
                    },
                ];
            }
        }

        return [];
    }

    private static async Task<PickedMediaFile?> ReadClipboardStorageFileAsync(
        IStorageFile file,
        CancellationToken ct)
    {
        Stream stream = await file.OpenReadAsync().ConfigureAwait(false);
        byte[] bytes;
        await using (stream.ConfigureAwait(false))
        {
            using MemoryStream ms = new();
            await stream.CopyToAsync(ms, ct).ConfigureAwait(false);
            bytes = ms.ToArray();
        }

        string fileName = file.Name;
        string contentType = InferMimeType(fileName);
        int width = 0;
        int height = 0;

        if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using MemoryStream imgStream = new(bytes, writable: false);
                using Bitmap bmp = new(imgStream);
                width = bmp.PixelSize.Width;
                height = bmp.PixelSize.Height;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        return new PickedMediaFile
        {
            FileName = fileName,
            ContentType = contentType,
            Data = bytes,
            ImageWidth = width,
            ImageHeight = height,
        };
    }

    private static string InferMimeType(string fileName)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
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
            _ => "application/octet-stream",
        };
    }
}
