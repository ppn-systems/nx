// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Avalonia.Media.Imaging;

namespace Nx.UI.Components.Media;

/// <summary>
/// Shared Avalonia <see cref="Bitmap"/> decoding helper.
/// </summary>
internal static class BitmapDecoder
{
    public static Bitmap? TryDecode(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            return ThumbnailDecoder.TryDecodeFull(bytes);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
