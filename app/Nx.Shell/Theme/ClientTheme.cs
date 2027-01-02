// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Nx.Releases.Branding;

namespace Nx.Shell.Theme;

/// <summary>
/// Installs the look of the chat client: the Fluent theme with its accent taken from the Nx palette, and the palette and
/// control styles for the whole application on top of it.
/// </summary>
internal static class ClientTheme
{
    public static void Install(Application application)
    {
        ClientStyles styles = new();
        if (!ClientBrand.IsDefault && Color.TryParse(ClientBrand.TileColorHex, out Color tileColor))
        {
            styles.Resources["Nx.BrandTile"] = new SolidColorBrush(tileColor);
        }

        FluentTheme fluent = new();
        fluent.Palettes[ThemeVariant.Light] = PaletteOf(styles, ThemeVariant.Light);
        fluent.Palettes[ThemeVariant.Dark] = PaletteOf(styles, ThemeVariant.Dark);
        application.Styles.Add(fluent);
        application.Styles.Add(styles);
    }

    private static ColorPaletteResources PaletteOf(ClientStyles styles, ThemeVariant theme)
        => styles.TryGetResource("Nx.PrimaryButtonBg", theme, out object? accent) && accent is ISolidColorBrush brush
            ? new ColorPaletteResources { Accent = brush.Color }
            : throw new InvalidOperationException("The theme resources hold no accent colour.");
}
