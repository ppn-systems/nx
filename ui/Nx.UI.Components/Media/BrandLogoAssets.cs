// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nx.Releases.Branding;

namespace Nx.UI.Components.Media;

/// <summary>
/// Loads the active client brand's logo assets, preferring Win32 resources stamped into a single-shell Windows
/// executable and falling back to the compiled Avalonia resources on all other builds.
/// </summary>
public static class BrandLogoAssets
{
    private static readonly Uri s_defaultIcoUri = new("avares://Nx.UI.Components/Assets/logo.ico");
    private static readonly Uri s_defaultPngUri = new("avares://Nx.UI.Components/Assets/logo.png");
    private static readonly Lazy<Bitmap> s_logoBitmap = new(LoadLogoBitmap);

    /// <summary>Gets the cached brand logo bitmap used on the onboarding and start screens.</summary>
    public static Bitmap LogoBitmap => s_logoBitmap.Value;

    /// <summary>Opens a readable stream for the brand's <c>.ico</c> asset used by the window and tray icons.</summary>
    public static Stream OpenIcoStream()
    {
        byte[]? embedded = ClientBrand.ReadEmbeddedLogoIco();
        return embedded is { Length: > 0 }
            ? new MemoryStream(embedded, writable: false)
            : AssetLoader.Open(s_defaultIcoUri);
    }

    private static Bitmap LoadLogoBitmap()
    {
        byte[]? embedded = ClientBrand.ReadEmbeddedLogoPng();
        if (embedded is { Length: > 0 })
        {
            using MemoryStream stream = new(embedded, writable: false);
            return new Bitmap(stream);
        }

        using Stream asset = AssetLoader.Open(s_defaultPngUri);
        return new Bitmap(asset);
    }
}
