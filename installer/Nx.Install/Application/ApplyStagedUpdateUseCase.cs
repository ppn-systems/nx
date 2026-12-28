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

/// <summary>Use case that applies an already verified staged update archive with automatic crash rollback.</summary>
public sealed class ApplyStagedUpdateUseCase
{
    private readonly IProcessController _processController;
    private readonly IUninstallRegistry _uninstallRegistry;
    private readonly IAtomicDirectorySwapper _swapper;
    private readonly PackageDeploymentService _deploymentService;

    /// <summary>Initializes a new <see cref="ApplyStagedUpdateUseCase"/>.</summary>
    public ApplyStagedUpdateUseCase(
        IProcessController processController,
        IUninstallRegistry uninstallRegistry,
        IAtomicDirectorySwapper swapper,
        PackageDeploymentService deploymentService)
    {
        ArgumentNullException.ThrowIfNull(processController);
        ArgumentNullException.ThrowIfNull(uninstallRegistry);
        ArgumentNullException.ThrowIfNull(swapper);
        ArgumentNullException.ThrowIfNull(deploymentService);

        _processController = processController;
        _uninstallRegistry = uninstallRegistry;
        _swapper = swapper;
        _deploymentService = deploymentService;
    }

    /// <summary>Applies the staged archive in <paramref name="command"/> and rolls back on immediate launch failure.</summary>
    public async Task ExecuteAsync(
        BrandInstallProfile brand,
        InstallCommand command,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.StagedZipPath) || !File.Exists(command.StagedZipPath))
        {
            throw new FileNotFoundException("Staged update archive was not found.", command.StagedZipPath);
        }

        if (command.WaitPid > 0)
        {
            progress?.Report(new InstallProgress(InstallStrings.StoppingRunningApp, 0.1));
            await _processController.WaitForExitAsync(command.WaitPid, cancellationToken).ConfigureAwait(false);
        }

        _processController.StopProcessesInDirectory(command.InstallDir);
        string version = string.IsNullOrWhiteSpace(command.TargetVersion) ? brand.BuildVersion : command.TargetVersion;
        bool machineScope = _uninstallRegistry.HasMachineEntry(brand.Slug)
            || InstallLayoutPolicy.IsUnderProgramFiles(command.InstallDir);
        bool registerUninstall = _uninstallRegistry.HasAnyEntry(brand.Slug);

        await _deploymentService.DeployAsync(
            brand,
            command.StagedZipPath,
            command.InstallDir,
            version,
            createStartMenuShortcut: false,
            createDesktopShortcut: false,
            registerWindowsStartup: false,
            machineScope,
            registerUninstallEntry: registerUninstall,
            verifyHealthyStartup: true,
            command.LaunchAfter,
            progress,
            cancellationToken).ConfigureAwait(false);

        _swapper.TryDeleteFile(command.StagedZipPath);
        progress?.Report(new InstallProgress(InstallStrings.UpdateApplied, 1.0));
    }
}
