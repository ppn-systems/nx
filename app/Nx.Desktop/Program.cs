// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Labs.Notifications;
using Nx.Desktop.Notifications;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.UI.Core.Storage;
using Nx.UI.Showcase;

namespace Nx.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        bool isShowcase = Array.IndexOf(args, "--showcase") >= 0;
        if (isShowcase)
        {
            ShowcaseHost.SessionFactory = static () => new ShowcaseWorkspaceSession();
        }

        // Before Avalonia: a second start must not open the session vault and the local store again.
        if (!SingleInstance.TryStart(ClientStoragePaths.AppDataRootDirectory, isShowcase, out SingleInstance? instance))
        {
            return;
        }

        using (instance)
        {
            DesktopHost.Instance = instance;
            AppBuilder builder = BuildAvaloniaApp();
            if (NativeNotificationManager.Current is { } manager)
            {
                DesktopHost.Notifier = new PackageDesktopNotifier(manager);
            }

            _ = builder.StartWithClassicDesktopLifetime(args);
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = AppBuilder.Configure<ShellApplication>().UsePlatformDetect()
            .With(new Win32PlatformOptions { OverlayPopups = true }).WithInterFont().LogToTrace();

        // The package registers a manager on Linux too, where the app keeps its in-app toast.
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? builder.WithAppNotifications(new AppNotificationOptions { AppName = "Nx", ClearOnAppClose = true })
            : builder;
    }
}
