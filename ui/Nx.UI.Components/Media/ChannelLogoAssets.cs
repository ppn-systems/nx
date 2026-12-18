// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Nx.UI.Components.Media;

/// <summary>
/// Cached official Zalo and Facebook channel logo <see cref="Bitmap"/> assets embedded in <c>Nx.UI.Components</c>.
/// </summary>
internal static class ChannelLogoAssets
{
    private static readonly Lazy<Bitmap?> s_zalo = new(() => LoadAsset("avares://Nx.UI.Components/Assets/zalo.png"));
    private static readonly Lazy<Bitmap?> s_facebook = new(() => LoadAsset("avares://Nx.UI.Components/Assets/facebook.png"));

    public static Bitmap? Zalo => s_zalo.Value;

    public static Bitmap? Facebook => s_facebook.Value;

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
