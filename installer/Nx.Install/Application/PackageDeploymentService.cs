// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.Install.Presentation;

namespace Nx.Install.Application;

/// <summary>Transactional deployment service that extracts, swaps, integrates with the OS, and rolls back on failure.</summary>
public sealed class PackageDeploymentService
{
    private readonly IArchiveExtractor _extractor;
    private readonly IAtomicDirectorySwapper _swapper;
    private readonly IProcessController _processController;
    private readonly IUninstallRegistry _uninstallRegistry;
    private readonly IShortcutManager _shortcutManager;
    private readonly IStartupRegistrar _startupRegistrar;

    /// <summary>Initializes a new <see cref="PackageDeploymentService"/>.</summary>
    public PackageDeploymentService(
        IArchiveExtractor extractor,
        IAtomicDirectorySwapper swapper,
        IProcessController processController,
        IUninstallRegistry uninstallRegistry,
        IShortcutManager shortcutManager,
        IStartupRegistrar startupRegistrar)
    {
        ArgumentNullException.ThrowIfNull(extractor);
        ArgumentNullException.ThrowIfNull(swapper);
        ArgumentNullException.ThrowIfNull(processController);
        ArgumentNullException.ThrowIfNull(uninstallRegistry);
        ArgumentNullException.ThrowIfNull(shortcutManager);
        ArgumentNullException.ThrowIfNull(startupRegistrar);

        _extractor = extractor;
        _swapper = swapper;
        _processController = processController;
        _uninstallRegistry = uninstallRegistry;
        _shortcutManager = shortcutManager;
        _startupRegistrar = startupRegistrar;
    }

    /// <summary>Atomically deploys <paramref name="archivePath"/> into <paramref name="installDir"/> with rollback safety.</summary>
    public async Task DeployAsync(
        BrandInstallProfile brand,
        string archivePath,
        string installDir,
        string version,
        bool createStartMenuShortcut,
        bool createDesktopShortcut,
        bool registerWindowsStartup,
        bool machineScope,
        bool registerUninstallEntry,
        bool verifyHealthyStartup,
        bool launchAfter,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(installDir);

        string extractDir = InstallLayoutPolicy.GetExtractDirectory(installDir);
        string backupDir = InstallLayoutPolicy.GetBackupDirectory(installDir);
        _swapper.TryDeleteDirectory(extractDir);
        _swapper.TryDeleteDirectory(backupDir);
        _ = Directory.CreateDirectory(installDir);

        progress?.Report(new InstallProgress(InstallStrings.ExtractingFiles, 0.84));
        _extractor.ExtractSafely(archivePath, extractDir);

        progress?.Report(new InstallProgress(InstallStrings.BackingUp, 0.90));
        _ = Directory.CreateDirectory(backupDir);
        _swapper.MoveCurrentFilesToBackup(installDir, backupDir);

        try
        {
            _swapper.CommitExtractedFiles(extractDir, installDir);
            _swapper.TryDeleteDirectory(extractDir);

            string installedInstallerExe = _swapper.CopySelfInstaller(installDir, brand.InstallerExecutableFileName);
            string appExePath = Path.Combine(installDir, brand.ExecutableFileName);

            if (registerUninstallEntry)
            {
                _uninstallRegistry.Register(
                    brand.Slug,
                    brand.DisplayName,
                    brand.StorageCompany,
                    version,
                    installDir,
                    appExePath,
                    installedInstallerExe,
                    brand.DefaultServerHost,
                    machineScope);
            }

            if (registerWindowsStartup)
            {
                _startupRegistrar.SetEntry(brand.StartupWindowsFile, appExePath);
            }
            else
            {
                _startupRegistrar.SyncEntryIfPresent(brand.StartupWindowsFile, appExePath);
            }

            if (createStartMenuShortcut || createDesktopShortcut)
            {
                _shortcutManager.CreateShortcuts(
                    brand.DisplayName,
                    appExePath,
                    installDir,
                    brand.ApplicationId,
                    createStartMenuShortcut,
                    createDesktopShortcut,
                    allUsers: machineScope);
            }

            if (launchAfter && File.Exists(appExePath))
            {
                progress?.Report(new InstallProgress(InstallStrings.StartingApp, 0.96));
                await _processController.LaunchAndVerifyAsync(appExePath, verifyHealthyStartup, cancellationToken).ConfigureAwait(false);
            }

            _swapper.TryDeleteDirectory(backupDir);
        }
        catch
        {
            _swapper.TryDeleteDirectory(extractDir);
            _swapper.RollbackFromBackup(installDir, backupDir);

            if (verifyHealthyStartup && launchAfter)
            {
                string fallbackExe = Path.Combine(installDir, brand.ExecutableFileName);
                if (File.Exists(fallbackExe))
                {
                    await _processController.LaunchAndVerifyAsync(fallbackExe, verifyHealthyStartup: false, CancellationToken.None).ConfigureAwait(false);
                }
            }

            throw;
        }
    }
}
