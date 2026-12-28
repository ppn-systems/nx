// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Labs.Notifications;
using Nx.Desktop.Notifications;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.UI.Core.Branding;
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
            DesktopHost.StartsInTray = OperatingSystem.IsWindows() && !isShowcase && Array.IndexOf(args, DesktopHost.TrayArgument) >= 0;
            int? windowsBuild = OperatingSystem.IsWindows() ? Environment.OSVersion.Version.Build : null;
            AppBuilder builder = BuildAvaloniaApp(args, windowsBuild);

            // Not for the demo: it would share the running app's identity and remove its notifications on exit. Not on
            // Linux either, where the package registers a manager too and the app keeps its in-app toast.
            if (!isShowcase && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
            {
                builder = builder.WithAppNotifications(new AppNotificationOptions { AppName = ClientBrand.DisplayName, ClearOnAppClose = true });
            }

            if (NativeNotificationManager.Current is { } manager)
            {
                DesktopHost.Notifier = new PackageDesktopNotifier(manager);
            }

            _ = builder.StartWithClassicDesktopLifetime(args);
        }
    }

    // Without parameters for the Avalonia previewer, which looks for this signature.
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp([], windowsBuild: null);

    public static AppBuilder BuildAvaloniaApp(string[] args, int? windowsBuild)
        => AppBuilder.Configure<ShellApplication>().UsePlatformDetect()
            .With(DrawingOptions.Create(args, windowsBuild)).WithInterFont().LogToTrace();
}
