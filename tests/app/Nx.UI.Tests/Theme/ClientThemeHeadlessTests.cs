// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Nx.Shell.Theme;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Theme;

[Collection("Headless")]
public sealed class ClientThemeHeadlessTests
{
    [Fact]
    public async Task Install_GivesTheFluentThemeThePaletteAccentAndTheApplicationTheKeys()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                Application application = new();
                ClientTheme.Install(application);
                FluentTheme fluent = Assert.IsType<FluentTheme>(application.Styles[0]);

                foreach (ThemeVariant variant in (ThemeVariant[])[ThemeVariant.Light, ThemeVariant.Dark])
                {
                    Rgba ink = ThemePalette.Instance.Color((string)variant.Key, "Nx.PrimaryButtonBg");
                    Rgba onInk = ThemePalette.Instance.Color((string)variant.Key, "Nx.TextOnAccent");
                    Assert.Equal(Color.FromArgb(ink.A, ink.R, ink.G, ink.B), fluent.Palettes[variant].Accent);
                    // A Fluent key the palette overrides: without it the dark theme draws a white tick on a white box.
                    Assert.True(application.TryGetResource("CheckBoxCheckGlyphForegroundChecked", variant, out object? glyph));
                    Assert.Equal(Color.FromArgb(onInk.A, onInk.R, onInk.G, onInk.B), Assert.IsType<ISolidColorBrush>(glyph, exactMatch: false).Color);
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
