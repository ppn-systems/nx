// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;

namespace Nx.UI.Components.Views.Shell;

/// <summary>
/// The bands a phone leaves above and below the content, under its status bar and home indicator. They take the colour
/// of what borders on them, a header or the tab bar, and a dialog dims them with the rest of the screen.
/// </summary>
public sealed partial class AppShellView
{
    private (double Height, double Top, double Bottom, Color Above, Color Middle, Color Below) _bands;

    private void WatchSafeArea()
    {
        this.LayoutUpdated += (_, _) => this.PaintSafeArea();
        this.ActualThemeVariantChanged += (_, _) => this.PaintSafeArea();
    }

    private void PaintSafeArea()
    {
        double height = this.Bounds.Height;
        Thickness area = this.Padding;
        if (_shell is null || height <= 0 || (area.Top <= 0 && area.Bottom <= 0 && _bands == default))
        {
            return;
        }

        Color middle = this.ColorOf("Nx.Surface");
        bool workspace = _shell.IsShowingWorkspace;
        Color above = workspace ? this.ColorOf("Nx.SidebarBg") : middle;
        Color below = !workspace
            ? middle
            : this.ColorOf(_shell.ActiveWorkspace?.Navigation.IsMobileBottomBarVisible == true ? "Nx.RailBg" : "Nx.SidebarBg");

        if (DialogBehavior.TopOf(this) is { } dialog)
        {
            if (dialog.Classes.Contains("page"))
            {
                // A full page: its header is above, and below is what the class "plain" says it has.
                above = this.ColorOf("Nx.SidebarBg");
                below = dialog.Classes.Contains("plain") ? above : middle;
            }
            else if (FillOf(dialog) is { } fill)
            {
                above = Over(fill, above);
                below = Over(fill, below);
            }
        }

        (double, double, double, Color, Color, Color) bands = (height, area.Top, area.Bottom, above, middle, below);
        if (_bands == bands)
        {
            return;
        }

        _bands = bands;
        double top = Math.Clamp(area.Top / height, 0, 1);
        double bottom = Math.Clamp(1 - (area.Bottom / height), top, 1);
        this.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(above, 0),
                new GradientStop(above, top),
                new GradientStop(middle, top),
                new GradientStop(middle, bottom),
                new GradientStop(below, bottom),
                new GradientStop(below, 1),
            },
        };
    }

    private Color ColorOf(string key)
        => this.TryFindResource(key, this.ActualThemeVariant, out object? found) && found is ISolidColorBrush brush
            ? brush.Color
            : Colors.Transparent;

    // What a dialog paints over the whole screen: its root, or the first child of a root that is a whole view.
    private static Color? FillOf(Control dialog)
        => ((dialog as Border ?? dialog.GetVisualDescendants().OfType<Border>().FirstOrDefault())?.Background
            as ISolidColorBrush)?.Color;

    private static Color Over(Color top, Color under)
    {
        double alpha = top.A / 255.0;
        byte Mix(byte over, byte below) => (byte)Math.Round((over * alpha) + (below * (1 - alpha)));
        return new Color(byte.MaxValue, Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }
}
