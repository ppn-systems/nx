// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.UI.Showcase;

namespace Nx.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (Array.IndexOf(args, "--showcase") >= 0)
        {
            ShowcaseHost.SessionFactory = static () => new ShowcaseWorkspaceSession();
        }

        _ = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<ShellApplication>().UsePlatformDetect()
            .With(new Win32PlatformOptions { OverlayPopups = true }).WithInterFont().LogToTrace();
}
