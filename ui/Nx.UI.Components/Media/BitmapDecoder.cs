// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;

namespace Nx.UI.Components.Media;

/// <summary>
/// Shared Avalonia <see cref="Bitmap"/> decoding helper with weak-referenced byte-array caching.
/// </summary>
internal static class BitmapDecoder
{
    private static readonly ConditionalWeakTable<byte[], Bitmap> s_cache = new();

    public static Bitmap? TryDecode(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        if (s_cache.TryGetValue(bytes, out Bitmap? cached))
        {
            return cached;
        }

        try
        {
            Bitmap? decoded = ThumbnailDecoder.TryDecodeFull(bytes);
            if (decoded is not null)
            {
                _ = s_cache.TryAdd(bytes, decoded);
            }

            return decoded;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
