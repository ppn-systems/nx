// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.Install.Infrastructure.Storage;
using Nx.Install.Presentation;

namespace Nx.Install.Application;

/// <summary>Use case that cleanly removes application binaries and OS registrations while preserving encrypted user data.</summary>
public sealed class UninstallUseCase
{
    private readonly IProcessController _processController;
    private readonly IUninstallRegistry _uninstallRegistry;
    private readonly IShortcutManager _shortcutManager;
    private readonly IStartupRegistrar _startupRegistrar;
    private readonly Action<string>? _scheduleDeleteOnReboot;

    /// <summary>Initializes a new <see cref="UninstallUseCase"/>.</summary>
    public UninstallUseCase(
        IProcessController processController,
        IUninstallRegistry uninstallRegistry,
        IShortcutManager shortcutManager,
        IStartupRegistrar startupRegistrar,
        Action<string>? scheduleDeleteOnReboot = null)
    {
        ArgumentNullException.ThrowIfNull(processController);
        ArgumentNullException.ThrowIfNull(uninstallRegistry);
        ArgumentNullException.ThrowIfNull(shortcutManager);
        ArgumentNullException.ThrowIfNull(startupRegistrar);

        _processController = processController;
        _uninstallRegistry = uninstallRegistry;
        _shortcutManager = shortcutManager;
        _startupRegistrar = startupRegistrar;
        _scheduleDeleteOnReboot = scheduleDeleteOnReboot;
    }

    /// <summary>Executes safe uninstallation for <paramref name="command"/>.</summary>
    public Task ExecuteAsync(
        BrandInstallProfile brand,
        InstallCommand command,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        string userDataDir = InstallLayoutPolicy.GetUserDataDirectory(brand.StorageCompany, brand.StorageProduct);
        InstallLayoutPolicy.EnsureSafeUninstallTarget(command.InstallDir, userDataDir);

        progress?.Report(new InstallProgress(InstallStrings.StoppingRunningApp, 0.15));
        _processController.StopProcessesInDirectory(command.InstallDir);

        progress?.Report(new InstallProgress(InstallStrings.RemovingShortcuts, 0.40));
        _shortcutManager.RemoveShortcuts(brand.DisplayName);
        _startupRegistrar.RemoveEntry(brand.StartupWindowsFile);
        _uninstallRegistry.Remove(brand.Slug);

        progress?.Report(new InstallProgress(InstallStrings.RemovingFiles, 0.70));
        this.DeleteInstallDirectorySafely(command.InstallDir);

        progress?.Report(new InstallProgress(InstallStrings.UninstallCompleted, 1.0));
        return Task.CompletedTask;
    }

    private void DeleteInstallDirectorySafely(string installDir)
    {
        if (!Directory.Exists(installDir))
        {
            return;
        }

        string fullInstallDir = Path.GetFullPath(installDir);
        string? currentPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;
        string normalizedInstallDir = Path.TrimEndingDirectorySeparator(fullInstallDir) + Path.DirectorySeparatorChar;
        bool runningFromInstallDir = currentPath is not null
            && currentPath.StartsWith(normalizedInstallDir, StringComparison.OrdinalIgnoreCase);

        if (runningFromInstallDir && currentPath is not null)
        {
            IoRetry.Run(() =>
            {
                foreach (string entry in Directory.GetFileSystemEntries(installDir))
                {
                    string fullEntry = Path.GetFullPath(entry);
                    if (string.Equals(fullEntry, currentPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (Directory.Exists(entry))
                    {
                        Directory.Delete(entry, recursive: true);
                    }
                    else
                    {
                        File.Delete(entry);
                    }
                }
            });

            _scheduleDeleteOnReboot?.Invoke(currentPath);
            _scheduleDeleteOnReboot?.Invoke(installDir);
            return;
        }

        IoRetry.Run(() =>
        {
            if (Directory.Exists(installDir))
            {
                Directory.Delete(installDir, recursive: true);
            }
        });
    }
}
