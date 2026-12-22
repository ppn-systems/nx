// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Nx.UI.Components.Media;

/// <summary>
/// Cached channel logo <see cref="Bitmap"/> assets, keyed by the asset URI of a presentation row. Each image is decoded once.
/// </summary>
internal static class ChannelLogoAssets
{
    private static readonly ConcurrentDictionary<string, Lazy<Bitmap?>> s_logos = new(StringComparer.Ordinal);

    /// <summary>Gets the logo at <paramref name="assetUri"/>, or <see langword="null"/> when the URI is empty or cannot be loaded.</summary>
    public static Bitmap? TryGet(string assetUri)
        => string.IsNullOrEmpty(assetUri)
            ? null
            : s_logos.GetOrAdd(assetUri, static uri => new Lazy<Bitmap?>(() => LoadAsset(uri))).Value;

    private static Bitmap? LoadAsset(string uriString)
    {
        try
        {
            Uri uri = new(uriString);
            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            using System.IO.Stream stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.IOException)
        {
            return null;
        }
    }
}
