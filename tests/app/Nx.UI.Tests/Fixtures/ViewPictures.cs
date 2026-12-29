// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Nx.UI.Tests.Fixtures;

/// <summary>The app's colours for a view shown on its own, and its pictures for a pull request.</summary>
internal static class ViewPictures
{
    /// <summary>The app merges these on its top-level view, which a bare view does not have.</summary>
    public static Window Themed(this Window window)
    {
        foreach (string name in (string[])["ThemeResources", "Icons"])
        {
            Uri source = new($"avares://Nx.UI.Components/Themes/{name}.axaml");
            window.Resources.MergedDictionaries.Add(new ResourceInclude(source) { Source = source });
        }

        return window;
    }

    /// <summary>Writes a light and a dark frame when NX_TEST_PICTURES names a folder; a normal run writes nothing.</summary>
    public static void Save(Window window, string name, TopLevel? shown = null)
    {
        string? folder = Environment.GetEnvironmentVariable("NX_TEST_PICTURES");
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        foreach (ThemeVariant theme in (ThemeVariant[])[ThemeVariant.Light, ThemeVariant.Dark])
        {
            window.RequestedThemeVariant = theme;
            for (int i = 0; i < 8; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }

            using WriteableBitmap? frame = (shown ?? window).CaptureRenderedFrame();
            frame?.Save(Path.Combine(folder, $"{name}-{theme.Key}.png".ToLowerInvariant()), new PngBitmapEncoderOptions());
        }

        window.RequestedThemeVariant = ThemeVariant.Light;
        Dispatcher.UIThread.RunJobs();
    }
}
