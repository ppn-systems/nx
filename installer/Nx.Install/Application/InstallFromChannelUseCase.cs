// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.Install.Presentation;
using Nx.UI.Core.Updates;

namespace Nx.Install.Application;

/// <summary>Use case that resolves a release from the brand catalog, downloads and verifies it, and deploys it atomically.</summary>
public sealed class InstallFromChannelUseCase
{
    private readonly IReleaseCatalog _releaseCatalog;
    private readonly IArtifactDownloader _downloader;
    private readonly IProcessController _processController;
    private readonly IAtomicDirectorySwapper _swapper;
    private readonly PackageDeploymentService _deploymentService;

    /// <summary>Initializes a new <see cref="InstallFromChannelUseCase"/>.</summary>
    public InstallFromChannelUseCase(
        IReleaseCatalog releaseCatalog,
        IArtifactDownloader downloader,
        IProcessController processController,
        IAtomicDirectorySwapper swapper,
        PackageDeploymentService deploymentService)
    {
        ArgumentNullException.ThrowIfNull(releaseCatalog);
        ArgumentNullException.ThrowIfNull(downloader);
        ArgumentNullException.ThrowIfNull(processController);
        ArgumentNullException.ThrowIfNull(swapper);
        ArgumentNullException.ThrowIfNull(deploymentService);

        _releaseCatalog = releaseCatalog;
        _downloader = downloader;
        _processController = processController;
        _swapper = swapper;
        _deploymentService = deploymentService;
    }

    /// <summary>Executes channel discovery, verified download, and atomic installation.</summary>
    public async Task<string> ExecuteAsync(
        BrandInstallProfile brand,
        InstallCommand command,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(command);

        progress?.Report(new InstallProgress(InstallStrings.CheckingRelease, 0.05));
        IReadOnlyList<ReleasePackage> available = await _releaseCatalog.ListAvailableAsync(brand, cancellationToken).ConfigureAwait(false);
        ReleasePackage selected = SelectRelease(available, command.TargetVersion);

        string stagingDir = InstallLayoutPolicy.GetStagingDirectory(command.InstallDir);
        _ = Directory.CreateDirectory(stagingDir);
        ReleaseArtifactEntry artifact = selected.Artifact;
        string stagedZipPath = Path.Combine(
            stagingDir,
            string.IsNullOrWhiteSpace(artifact.FileName)
                ? $"{brand.AssemblyName}-{selected.Version}.zip"
                : artifact.FileName);

        progress?.Report(new InstallProgress(InstallStrings.Downloading(brand.DisplayName, selected.Version), 0.15));
        await _downloader.DownloadAndVerifyAsync(brand, artifact, stagedZipPath, progress, cancellationToken).ConfigureAwait(false);

        progress?.Report(new InstallProgress(InstallStrings.StoppingRunningApp, 0.80));
        _processController.StopProcessesInDirectory(command.InstallDir);

        bool machineScope = command.MachineScope || InstallLayoutPolicy.IsUnderProgramFiles(command.InstallDir);
        await _deploymentService.DeployAsync(
            brand,
            stagedZipPath,
            command.InstallDir,
            selected.Version,
            createStartMenuShortcut: true,
            createDesktopShortcut: true,
            registerWindowsStartup: false,
            machineScope,
            registerUninstallEntry: true,
            verifyHealthyStartup: false,
            command.LaunchAfter,
            progress,
            cancellationToken).ConfigureAwait(false);

        _swapper.TryDeleteDirectory(stagingDir);
        progress?.Report(new InstallProgress(InstallStrings.InstallCompleted, 1.0));
        return selected.Version;
    }

    private static ReleasePackage SelectRelease(IReadOnlyList<ReleasePackage> available, string? targetVersion)
    {
        if (string.IsNullOrWhiteSpace(targetVersion))
        {
            return available[0];
        }

        string normalizedTarget = targetVersion.Trim().TrimStart('v', 'V');
        foreach (ReleasePackage candidate in available)
        {
            if (string.Equals(candidate.Version, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return available[0];
    }
}
