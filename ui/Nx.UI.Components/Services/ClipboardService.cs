// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;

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
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The platform can read the bitmap after this returns.")]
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

        // Not disposed: the platform can read it after this returns.
        Bitmap? bmp = Media.ThumbnailDecoder.TryDecodeFull(imageBytes);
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
        // Files that were all refused are said; the picture of their icon or preview is not attached in their place.
        if (storageItems is { Length: > 0 })
        {
            return await StorageItemReader.ReadForAttachingAsync(storageItems, ct).ConfigureAwait(true);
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
}
