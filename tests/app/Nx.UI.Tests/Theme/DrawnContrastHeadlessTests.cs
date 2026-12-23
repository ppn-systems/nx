// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Nx.Shell.Theme;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Theme;

/// <summary>
/// Contrast of what the control templates really paint: a template can dim or replace the colour of a key, so placeholders
/// and disabled ink buttons are measured on the rendered pixels.
/// </summary>
[Collection("Headless")]
public sealed class DrawnContrastHeadlessTests
{
    private static readonly string[] s_surfaces = ["Surface", "SurfaceRaised", "SidebarBg", "InternalNoteBackground"];

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public async Task Placeholder_IsReadableAsDrawn(string theme)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                List<string> failures = [];
                foreach (string surface in s_surfaces)
                {
                    // The composer draws its input without a fill and border, directly on the surface.
                    foreach (bool bare in (bool[])[false, true])
                    {
                        foreach (bool focused in (bool[])[false, true])
                        {
                            TextBox box = new() { PlaceholderText = "HHHH" };
                            if (bare)
                            {
                                box.Background = Brushes.Transparent;
                                box.BorderThickness = new Thickness(0);
                            }

                            (double ratio, Window window) = Draw(theme, surface, box, focused);
                            window.Close();
                            if (ratio < 4.5)
                            {
                                failures.Add(Describe($"placeholder on {surface}, bare {bare}, focused {focused}", ratio));
                            }
                        }
                    }
                }

                Assert.True(failures.Count == 0, string.Join("\n", failures));
                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("Light", "primary")]
    [InlineData("Dark", "primary")]
    [InlineData("Light", "send")]
    [InlineData("Dark", "send")]
    public async Task DisabledInkButton_KeepsAReadableLabelAndLooksDisabled(string theme, string styleClass)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                foreach (string surface in s_surfaces)
                {
                    TextBlock label = new() { Text = "HHHH" };
                    Button button = new() { Content = label, IsEnabled = false };
                    button.Classes.Add(styleClass);
                    ThemeVariant variant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
                    _ = button.Bind(Button.BackgroundProperty, button.GetResourceObservable("Nx.Accent"));
                    _ = button.Bind(Button.ForegroundProperty, button.GetResourceObservable("Nx.TextOnAccent"));

                    // The colours are read while the window is open: closing it takes the styles away.
                    (double ratio, Window window) = Draw(theme, surface, button, focused: false);

                    Assert.True(ratio >= 3.0, Describe($"disabled label on {surface}", ratio));
                    Assert.True(button.TryFindResource("Nx.Accent", variant, out object? ink));
                    Assert.NotEqual(
                        Assert.IsType<ISolidColorBrush>(ink, exactMatch: false).Color,
                        Assert.IsType<ISolidColorBrush>(label.Foreground, exactMatch: false).Color);
                    Assert.True(button.TryFindResource("Nx.DisabledText", variant, out object? muted));
                    Assert.Equal(
                        Assert.IsType<ISolidColorBrush>(muted, exactMatch: false).Color,
                        Assert.IsType<ISolidColorBrush>(label.Foreground, exactMatch: false).Color);
                    window.Close();
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static string Describe(string what, double ratio)
        => string.Create(CultureInfo.InvariantCulture, $"{what}: {ratio:0.00}:1");

    /// <summary>Renders the control on the surface and compares its fill with the ink that differs most from it.</summary>
    private static (double Ratio, Window Window) Draw(string theme, string surface, Control control, bool focused)
    {
        control.Width = 240;
        control.Height = 80;
        _ = control.SetValue(Avalonia.Controls.Primitives.TemplatedControl.FontSizeProperty, 40.0);
        _ = control.SetValue(Avalonia.Controls.Primitives.TemplatedControl.FontWeightProperty, FontWeight.Black);
        Window window = new()
        {
            Width = 320,
            Height = 160,
            RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        window.Styles.Add(new ClientStyles());
        _ = window.Bind(Window.BackgroundProperty, window.GetResourceObservable("Nx." + surface));
        window.Content = control;
        window.Show();
        if (focused)
        {
            _ = control.Focus();
        }

        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using WriteableBitmap frame = window.GetLastRenderedFrame() ?? throw new InvalidOperationException("No frame rendered.");
        Point origin = control.TranslatePoint(default, window)!.Value;

        // Inset past the border, the focus line and the rounded corners.
        PixelRect area = new((int)origin.X + 16, (int)origin.Y + 10, (int)control.Width - 32, (int)control.Height - 20);
        return (Ink(frame, area), window);
    }

    private static double Ink(WriteableBitmap frame, PixelRect area)
    {
        using ILockedFramebuffer buffer = frame.Lock();
        Dictionary<Rgba, int> counts = [];
        byte[] pixel = new byte[4];
        for (int y = area.Y; y < area.Bottom; y++)
        {
            for (int x = area.X; x < area.Right; x++)
            {
                Marshal.Copy(buffer.Address + (y * buffer.RowBytes) + (x * 4), pixel, 0, 4);
                bool bgra = buffer.Format == PixelFormats.Bgra8888;
                Rgba color = new(255, pixel[bgra ? 2 : 0], pixel[1], pixel[bgra ? 0 : 2]);
                counts[color] = counts.GetValueOrDefault(color) + 1;
            }
        }

        Rgba fill = default;
        int most = 0;
        foreach ((Rgba color, int count) in counts)
        {
            if (count > most)
            {
                (fill, most) = (color, count);
            }
        }

        double ratio = 1;
        foreach ((Rgba color, int count) in counts)
        {
            // A solid stem covers many pixels; a few odd ones are not text.
            if (count >= 20)
            {
                ratio = Math.Max(ratio, Rgba.Contrast(color, fill));
            }
        }

        return ratio;
    }
}
