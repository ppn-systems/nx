// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Application;
using Nx.Install.Domain;
using Nx.Install.Infrastructure.Releases;
using Nx.Install.Infrastructure.Storage;
using Nx.Install.Infrastructure.Windows;
using Nx.Install.Presentation;

namespace Nx.Install;

/// <summary>Composition Root for the standalone per-brand Windows quick installer, updater, and uninstaller.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand();
        string defaultInstallDir = InstallLayoutPolicy.GetDefaultInstallDirectory(brand.AssemblyName);
        InstallCommand command = InstallCommand.Parse(args, defaultInstallDir);

        if (OperatingSystem.IsWindows() && command.Operation == InstallOperation.Uninstall && !command.Silent && !command.Confirmed)
        {
            if (!WindowsProgressWindow.ConfirmUninstall())
            {
                return 0;
            }
        }

        bool promptVersionSelection = OperatingSystem.IsWindows()
            && command.Operation == InstallOperation.Install
            && !command.Silent
            && !command.Confirmed
            && string.IsNullOrWhiteSpace(command.TargetVersion);

        if (OperatingSystem.IsWindows()
            && !promptVersionSelection
            && !WindowsElevationService.IsProcessElevated()
            && (command.MachineScope || WindowsElevationService.RequiresElevation(command.InstallDir)))
        {
            string forwardedArgs = BuildForwardedArguments(args, appendConfirmed: command.Operation == InstallOperation.Uninstall && !command.Confirmed);
            return WindowsElevationService.TryStartElevated(forwardedArgs, out _) ? 0 : 1;
        }

        using Mutex singleInstance = new(initiallyOwned: false, InstallLayoutPolicy.GetInstallerMutexName(brand.Slug));
        bool acquired = false;
        try
        {
            TimeSpan wait = command.Operation == InstallOperation.Install && !command.Confirmed
                ? TimeSpan.Zero
                : TimeSpan.FromSeconds(10);
            try
            {
                acquired = singleInstance.WaitOne(wait);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                if (OperatingSystem.IsWindows() && !command.Silent)
                {
                    if (!WindowsVersionSelectorWindow.TryFocusExistingWindow())
                    {
                        WindowsProgressWindow.FocusExistingWindow();
                    }
                }

                return 0;
            }

            using HttpClient httpClient = new() { Timeout = TimeSpan.FromMinutes(10) };
            CachingReleaseCatalog releaseCatalog = ComposeReleaseCatalog(httpClient);

            if (OperatingSystem.IsWindows() && promptVersionSelection)
            {
                bool isElevated = WindowsElevationService.IsProcessElevated();
                while (true)
                {
                    InstallSelection? selection = WindowsVersionSelectorWindow.SelectRelease(
                        brand,
                        releaseCatalog,
                        command.InstallDir,
                        command.MachineScope,
                        isElevated,
                        releaseCatalog.Invalidate);
                    if (selection is null)
                    {
                        return 0;
                    }

                    command = command with
                    {
                        TargetVersion = selection.TargetVersion,
                        InstallDir = selection.InstallDir,
                        MachineScope = selection.MachineScope,
                        Confirmed = true,
                    };

                    if (!isElevated && (command.MachineScope || WindowsElevationService.RequiresElevation(command.InstallDir)))
                    {
                        singleInstance.ReleaseMutex();
                        acquired = false;

                        string elevatedArgs = command.ToElevatedInstallArguments(WindowsElevationService.QuoteArgument);
                        if (WindowsElevationService.TryStartElevated(elevatedArgs, out bool cancelledByUser))
                        {
                            return 0;
                        }

                        if (!cancelledByUser)
                        {
                            return 1;
                        }

                        try
                        {
                            acquired = singleInstance.WaitOne(TimeSpan.FromSeconds(2));
                        }
                        catch (AbandonedMutexException)
                        {
                            acquired = true;
                        }

                        continue;
                    }

                    break;
                }
            }

            InstallCoordinator coordinator = ComposeCoordinator(httpClient, releaseCatalog);

            if (command.Silent || !OperatingSystem.IsWindows())
            {
                return RunHeadlessAsync(coordinator, brand, command).GetAwaiter().GetResult();
            }

            return WindowsProgressWindow.Run((progress, ct) => coordinator.ExecuteAsync(brand, command, progress, ct));
        }
        finally
        {
            if (acquired)
            {
                singleInstance.ReleaseMutex();
            }
        }
    }

    private static CachingReleaseCatalog ComposeReleaseCatalog(HttpClient httpClient)
    {
        return new CachingReleaseCatalog(
            new FallbackReleaseCatalog(
                new ManifestReleaseCatalog(httpClient),
                new GitHubReleasesApiCatalog(httpClient)));
    }

    private static InstallCoordinator ComposeCoordinator(HttpClient httpClient, IReleaseCatalog releaseCatalog)
    {
        ResumableArtifactDownloader downloader = new(httpClient);
        ZipArchiveExtractor extractor = new();
        FileSystemDirectorySwapper swapper = new();
        RestartManagerProcessController processController = new();
        WindowsUninstallRegistry uninstallRegistry = new();
        WindowsShellShortcutManager shortcutManager = new();
        WindowsStartupRegistrar startupRegistrar = new();

        PackageDeploymentService deploymentService = new(
            extractor,
            swapper,
            processController,
            uninstallRegistry,
            shortcutManager,
            startupRegistrar);

        InstallFromChannelUseCase installUseCase = new(
            releaseCatalog,
            downloader,
            processController,
            swapper,
            deploymentService);

        ApplyStagedUpdateUseCase updateUseCase = new(
            processController,
            uninstallRegistry,
            swapper,
            deploymentService);

        UninstallUseCase uninstallUseCase = new(
            processController,
            uninstallRegistry,
            shortcutManager,
            startupRegistrar,
            WindowsElevationService.ScheduleDeleteOnReboot);

        return new InstallCoordinator(installUseCase, updateUseCase, uninstallUseCase);
    }

    private static string BuildForwardedArguments(string[] args, bool appendConfirmed)
    {
        string joined = string.Join(' ', Array.ConvertAll(args, WindowsElevationService.QuoteArgument));
        if (!appendConfirmed)
        {
            return joined;
        }

        return string.IsNullOrEmpty(joined) ? "--confirmed" : $"{joined} --confirmed";
    }

    private static async Task<int> RunHeadlessAsync(
        InstallCoordinator coordinator,
        BrandInstallProfile brand,
        InstallCommand command)
    {
        try
        {
            await coordinator.ExecuteAsync(brand, command, progress: null, CancellationToken.None).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Console.Error.WriteLineAsync(InstallStrings.FormatError(ex, brand.DisplayName)).ConfigureAwait(false);
            return 1;
        }
    }
}
