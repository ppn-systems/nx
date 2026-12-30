// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Application;
using Nx.Install.Domain;
using Nx.Install.Infrastructure;
using Nx.Install.Infrastructure.Releases;
using Nx.Install.Infrastructure.Windows;
using Nx.Install.Presentation;

// Libraries are looked for in System32 only: the installer is often started from a folder anyone can write to.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Nx.Install;

/// <summary>Composition root of the per-brand installer, updater and uninstaller.</summary>
internal static partial class Program
{
    private const uint LoadLibrarySearchSystem32 = 0x00000800;

    [STAThread]
    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            return WorkerChannel.Failed;
        }

        // First: see SystemLibraries. Nothing of .NET may load a library before it.
        SystemLibraries.LoadFirst();
        _ = SetDefaultDllDirectories(LoadLibrarySearchSystem32);
        BundledAssemblies.LoadAll();

        // The MSI starts the window inside its setup folder, and a current directory keeps a folder from being removed.
        Environment.CurrentDirectory = Environment.SystemDirectory;
        BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand();
        InstallLocations locations = InstallLocations.Current(brand);
        InstallCommand command = InstallCommand.Parse(args);
        string? selfPath = Environment.ProcessPath;

        // Before any window or download.
        if (WindowsFloor.Refuses(command.Operation, Environment.OSVersion.Version))
        {
            return RefuseWindows(brand, locations, command);
        }

        WindowsUninstallRegistry entries = new();
        if (EditionRule.Refuses(
            command.Operation,
            Environment.Is64BitOperatingSystem,
            entries.HasMachineEntry(brand.Slug),
            entries.HasOtherViewEntry(brand.Slug)))
        {
            return RefuseEdition(brand, command);
        }

        switch (StartupRoute.Decide(command, locations, selfPath, WindowsElevationService.IsProcessElevated()))
        {
            case StartupKind.Worker:
                return WorkerChannel.ServeAsync(command, (progress, tryStart, cancellationToken) =>
                    RunMachineAsync(brand, locations, command, progress, tryStart, cancellationToken),
                    () => new RestartManagerProcessController().IsRunning(locations.ApplicationPath)).GetAwaiter().GetResult();

            case StartupKind.Silent:
                return RunSilentAsync(brand, locations, command).GetAwaiter().GetResult();

            case StartupKind.RefuseSilent:
                Console.Error.WriteLine(new SetupStrings(vietnamese: false, brand.DisplayName).Error(new InstallFailedException(InstallFailure.NeedsElevation)));
                return WorkerChannel.Failed;

            case StartupKind.Relocate:
                return ShowFailure(brand, () =>
                {
                    Relocate(command, selfPath!);
                    return WorkerChannel.Succeeded;
                });

            case StartupKind.Window:
            default:
                return ShowFailure(brand, () => OperatingSystem.IsWindows() ? RunWindow(brand, locations, command, selfPath) : WorkerChannel.Failed);
        }
    }

    // In the window's language, or on stderr for a silent run.
    [SupportedOSPlatform("windows")]
    private static int RefuseWindows(BrandInstallProfile brand, InstallLocations locations, InstallCommand command)
    {
        if (command.Silent)
        {
            Console.Error.WriteLine(new SetupStrings(vietnamese: false, brand.DisplayName).TooOld());
            return WorkerChannel.Failed;
        }

        bool vietnamese = new WindowsUninstallRegistry().GetSetupLanguage(brand.Slug) is { } stored
            ? stored == "vi"
            : SetupStrings.IsVietnameseLanguage(Win32.GetUserDefaultUILanguage());
        RestartManagerProcessController controller = new();
        return WindowStartup.TellAndStartAgainAsync(
            command,
            new SetupStrings(vietnamese, brand.DisplayName).TooOld(),
            message => _ = Win32.MessageBoxW(0, message, brand.DisplayName, Win32.MbIconError),
            pid => controller.WaitForExitAsync(pid, CancellationToken.None),
            () => StartInstalledAppAsync(brand, locations, controller)).GetAwaiter().GetResult();
    }

    // After an update that did not happen, the app may still be the earlier per-user one.
    private static Task StartInstalledAppAsync(BrandInstallProfile brand, InstallLocations locations, RestartManagerProcessController controller) =>
        controller.LaunchAsync(
            File.Exists(locations.ApplicationPath)
                ? locations.ApplicationPath
                : Path.Combine(locations.EarlierUserDirectory, brand.ExecutableFileName),
            verify: false,
            CancellationToken.None);

    // Never two editions of a brand on one computer: a message in the window's place, or on stderr for a silent run.
    private static int RefuseEdition(BrandInstallProfile brand, InstallCommand command)
    {
        if (command.Silent)
        {
            Console.Error.WriteLine(new SetupStrings(vietnamese: false, brand.DisplayName).OtherEdition);
        }
        else if (OperatingSystem.IsWindows())
        {
            SetupStrings strings = new(SetupStrings.IsVietnameseLanguage(Win32.GetUserDefaultUILanguage()), brand.DisplayName);
            _ = Win32.MessageBoxW(0, strings.OtherEdition, brand.DisplayName, Win32.MbIconError);
        }

        return WorkerChannel.Failed;
    }

    [SupportedOSPlatform("windows")]
    private static int ShowFailure(BrandInstallProfile brand, Func<int> open) => WindowStartup.Run(
        open,
        new SetupStrings(SetupStrings.IsVietnameseLanguage(Win32.GetUserDefaultUILanguage()), brand.DisplayName),
        message => _ = Win32.MessageBoxW(0, message, brand.DisplayName, Win32.MbIconError));

    // The window of an uninstaller runs from the temporary folder, so that nothing of it keeps the install folder.
    private static void Relocate(InstallCommand command, string selfPath)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ppn-uninstall-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        string copy = Path.Combine(folder, Path.GetFileName(selfPath));
        File.Copy(selfPath, copy);
        using Process? started = Process.Start(new ProcessStartInfo
        {
            FileName = copy,
            Arguments = (command with { FromTemp = true }).ToArguments(),
            WorkingDirectory = folder,
        });
    }

    [SupportedOSPlatform("windows")]
    private static int RunWindow(BrandInstallProfile brand, InstallLocations locations, InstallCommand command, string? selfPath)
    {
        using Mutex single = new(initiallyOwned: true, @"Local\PPNSystems.Install." + brand.Slug, out bool first);
        if (!first)
        {
            SetupStrings strings = new(SetupStrings.IsVietnameseLanguage(Win32.GetUserDefaultUILanguage()), brand.DisplayName);
            RestartManagerProcessController controller = new();
            return WindowStartup.SecondAsync(
                command,
                strings,
                message => _ = Win32.MessageBoxW(0, message, brand.DisplayName, Win32.MbIconError),
                () => SetupWindow.FocusExisting(brand.Slug),
                pid => controller.WaitForExitAsync(pid, CancellationToken.None),
                () => StartInstalledAppAsync(brand, locations, controller)).GetAwaiter().GetResult();
        }

        using HttpClient httpClient = new() { Timeout = TimeSpan.FromMinutes(10) };
        CachingReleaseCatalog catalog = ComposeCatalog(httpClient);
        WindowsUninstallRegistry registry = new();
        RestartManagerProcessController processes = new();
        UserCleanup cleanup = new(brand, locations, registry, new WindowsShellShortcutManager(), processes, new WindowsStartupRegistrar(), selfPath);

        using SetupWindow window = new(brand);
        SetupActions actions = new(
            brand,
            locations,
            catalog,
            registry,
            processes,
            cleanup,
            (arguments, afterSuccess) =>
                ElevationTarget.Choose(!Environment.Is64BitProcess, command.FromTemp, selfPath!, locations, File.Exists, afterSuccess) is not { } worker
                    ? throw new InstallFailedException(InstallFailure.NeedsMsi)
                    : WindowsElevationService.StartElevated(worker, arguments) is { } process ? new WindowsWorkerProcess(process) : null,
            window.ChooseFromMenu);
        WizardModel model = new(
            brand,
            command,
            actions,
            window.Post,
            SetupStrings.IsVietnameseLanguage(Win32.GetUserDefaultUILanguage()),
            locations.InstallDirectory);
        return window.Run(brand.Slug, model);
    }

    private static async Task<int> RunSilentAsync(BrandInstallProfile brand, InstallLocations locations, InstallCommand command)
    {
        try
        {
            await RunMachineAsync(brand, locations, command, progress: null, tryStart: null, CancellationToken.None).ConfigureAwait(false);
            UserCleanup cleanup = new(brand, locations, new WindowsUninstallRegistry(), new WindowsShellShortcutManager(), new RestartManagerProcessController(), new WindowsStartupRegistrar(), Environment.ProcessPath);
            if (command.Operation == InstallOperation.Uninstall)
            {
                cleanup.AfterUninstall(deleteData: false);
            }
            else
            {
                cleanup.AfterInstall(command);
            }

            return WorkerChannel.Succeeded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetupStrings strings = new(vietnamese: false, brand.DisplayName);
            await Console.Error.WriteLineAsync(strings.Error(WorkerChannel.Describe(ex))).ConfigureAwait(false);
            return WorkerChannel.Failed;
        }
    }

    // Elevated: one at a time on the whole computer.
    private static async Task RunMachineAsync(
        BrandInstallProfile brand,
        InstallLocations locations,
        InstallCommand command,
        IProgress<InstallProgress>? progress,
        Func<CancellationToken, Task<bool>>? tryStart,
        CancellationToken cancellationToken)
    {
        using HttpClient httpClient = new() { Timeout = TimeSpan.FromMinutes(10) };
        MachineInstaller installer = new(
            brand,
            locations,
            ComposeCatalog(httpClient),
            httpClient,
            new RestartManagerProcessController(),
            new WindowsUninstallRegistry(),
            new WindowsShellShortcutManager(),
            new WindowsMsiProducts(),
            WindowsElevationService.ScheduleDeleteOnReboot,
            Environment.ProcessPath);
        await installer.RunAsync(command, progress, tryStart, cancellationToken).ConfigureAwait(false);
    }

    private static CachingReleaseCatalog ComposeCatalog(HttpClient httpClient) => new(
        new FallbackReleaseCatalog(new ManifestReleaseCatalog(httpClient), new GitHubReleasesApiCatalog(httpClient)));

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int SetDefaultDllDirectories(uint directoryFlags);
}
