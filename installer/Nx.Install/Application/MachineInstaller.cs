// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.Install.Infrastructure.Storage;
using Nx.UI.Core.Updates;

namespace Nx.Install.Application;

/// <summary>
/// Everything that changes Program Files and the machine's registry, run elevated. It takes a version, never a file it
/// has to believe: the archive is downloaded or copied into the work folder, which only administrators can write, and
/// only that copy is checked against the release catalogue and extracted.
/// </summary>
public sealed class MachineInstaller
{
    private readonly BrandInstallProfile _brand;
    private readonly InstallLocations _locations;
    private readonly IReleaseCatalog _catalog;
    private readonly HttpClient _httpClient;
    private readonly IProcessController _processes;
    private readonly IUninstallRegistry _registry;
    private readonly IShortcutManager _shortcuts;
    private readonly IMsiProducts _products;
    private readonly Action<string> _deleteOnReboot;
    private readonly string? _selfPath;

    /// <summary>Initializes a new <see cref="MachineInstaller"/>. <paramref name="selfPath"/> is the running installer.</summary>
    public MachineInstaller(
        BrandInstallProfile brand,
        InstallLocations locations,
        IReleaseCatalog catalog,
        HttpClient httpClient,
        IProcessController processes,
        IUninstallRegistry registry,
        IShortcutManager shortcuts,
        IMsiProducts products,
        Action<string> deleteOnReboot,
        string? selfPath)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(shortcuts);
        ArgumentNullException.ThrowIfNull(products);
        ArgumentNullException.ThrowIfNull(deleteOnReboot);

        _brand = brand;
        _locations = locations;
        _catalog = catalog;
        _httpClient = httpClient;
        _processes = processes;
        _registry = registry;
        _shortcuts = shortcuts;
        _products = products;
        _deleteOnReboot = deleteOnReboot;
        _selfPath = selfPath;
    }

    /// <summary>
    /// Runs <paramref name="command"/>. <paramref name="tryStart"/> starts the new version as the signed-in user and
    /// says whether it stayed up; an update that did not is put back. Without it nothing is tried.
    /// </summary>
    public async Task RunAsync(
        InstallCommand command,
        IProgress<InstallProgress>? progress,
        Func<CancellationToken, Task<bool>>? tryStart,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Operation == InstallOperation.Uninstall)
        {
            this.Uninstall(progress);
            return;
        }

        this.ClearWork();
        string work = Path.Combine(_locations.WorkDirectory, Guid.NewGuid().ToString("N"));
        try
        {
            _ = Directory.CreateDirectory(work);

            // A fixed name: nothing of the command line or of the catalogue names a file here.
            string archive = Path.Combine(work, "package.zip");
            string version = command.Operation == InstallOperation.Install
                ? await this.DownloadAsync(command.TargetVersion, archive, progress, cancellationToken).ConfigureAwait(false)
                : await this.TakeStagedAsync(command, archive, progress, cancellationToken).ConfigureAwait(false);

            await this.DeployAsync(command, archive, work, version, progress, tryStart, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.ClearWork();
        }
    }

    private async Task<IReadOnlyList<ReleasePackage>> ListAsync(IProgress<InstallProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new InstallProgress(InstallStage.Checking, 0.02));
        return await _catalog.ListAvailableAsync(_brand, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> DownloadAsync(
        string? targetVersion,
        string archive,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReleasePackage> available = await this.ListAsync(progress, cancellationToken).ConfigureAwait(false);
        ReleasePackage release = ReleaseChoice.Select(available, targetVersion);
        progress?.Report(new InstallProgress(InstallStage.Downloading, 0.05, 0, release.Artifact.SizeBytes));
        try
        {
            await VerifiedArtifactDownloader.DownloadAsync(
                _httpClient,
                release.Artifact,
                archive,
                transfer => progress?.Report(new InstallProgress(
                    InstallStage.Downloading,
                    0.05 + (0.70 * Math.Clamp((double)transfer.DownloadedBytes / transfer.TotalBytes, 0d, 1d)),
                    transfer.DownloadedBytes,
                    transfer.TotalBytes,
                    transfer.BytesPerSecond)),
                (attempt, _) => progress?.Report(new InstallProgress(InstallStage.Retrying, 0.05, Attempt: attempt)),
                timeProvider: null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new InstallFailedException(InstallFailure.ArchiveRejected, ex.Message);
        }

        return release.Version;
    }

    private async Task<string> TakeStagedAsync(
        InstallCommand command,
        string archive,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.StagedZipPath) || !File.Exists(command.StagedZipPath))
        {
            throw new InstallFailedException(InstallFailure.ArchiveRejected, "The downloaded update was not found.");
        }

        if (string.IsNullOrWhiteSpace(command.TargetVersion))
        {
            throw new InstallFailedException(InstallFailure.VersionNotOffered);
        }

        File.Copy(command.StagedZipPath, archive, overwrite: true);
        IReadOnlyList<ReleasePackage> available = await this.ListAsync(progress, cancellationToken).ConfigureAwait(false);
        ReleasePackage release = ReleaseChoice.Select(available, command.TargetVersion);

        progress?.Report(new InstallProgress(InstallStage.Verifying, 0.70));
        FileStream stream = File.OpenRead(archive);
        await using (stream.ConfigureAwait(false))
        {
            string digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
            if (stream.Length != release.Artifact.SizeBytes
                || !string.Equals(digest, release.Artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InstallFailedException(InstallFailure.ArchiveRejected, "The downloaded update is not the published one.");
            }
        }

        return release.Version;
    }

    private async Task DeployAsync(
        InstallCommand command,
        string archive,
        string work,
        string version,
        IProgress<InstallProgress>? progress,
        Func<CancellationToken, Task<bool>>? tryStart,
        CancellationToken cancellationToken)
    {
        progress?.Report(new InstallProgress(InstallStage.Extracting, 0.78));
        string extracted = Path.Combine(work, "new");
        ZipArchiveExtractor.ExtractSafely(archive, extracted);
        if (!File.Exists(Path.Combine(extracted, _brand.ExecutableFileName)))
        {
            throw new InstallFailedException(InstallFailure.ArchiveRejected, "The archive does not hold the app.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new InstallProgress(InstallStage.Stopping, 0.84));
        if (command.WaitPid > 0)
        {
            await _processes.WaitForExitAsync(command.WaitPid, cancellationToken).ConfigureAwait(false);
        }

        _processes.StopProcessesInDirectory(_locations.InstallDirectory, _brand.InstallerExecutableFileName);
        this.RemoveEarlierMsi();

        bool fresh = !_registry.HasMachineEntry(_brand.Slug);
        string backup = Path.Combine(work, "old");
        progress?.Report(new InstallProgress(InstallStage.Placing, 0.90));
        try
        {
            DirectorySwapper.MoveContents(_locations.InstallDirectory, backup);
            DirectorySwapper.MoveContents(extracted, _locations.InstallDirectory);
            this.PlaceInstaller(version);
            cancellationToken.ThrowIfCancellationRequested();

            if (tryStart is not null)
            {
                progress?.Report(new InstallProgress(InstallStage.Starting, 0.93));
                if (!await tryStart(cancellationToken).ConfigureAwait(false))
                {
                    _processes.StopProcessesInDirectory(_locations.InstallDirectory, _brand.InstallerExecutableFileName);
                    throw new InstallFailedException(InstallFailure.DidNotStart);
                }
            }

            progress?.Report(new InstallProgress(InstallStage.Registering, 0.97));
            _registry.Register(
                _brand.Slug,
                _brand.DisplayName,
                _brand.StorageCompany,
                version,
                _locations.InstallDirectory,
                _locations.ApplicationPath,
                _locations.InstallerPath,
                _brand.DefaultServerHost);

            // An update leaves the shortcuts as they are; one that arrives here from a per-user installation has none yet.
            if (command.Operation == InstallOperation.Install || fresh)
            {
                _shortcuts.SetShortcuts(
                    _brand.DisplayName,
                    _locations.ApplicationPath,
                    _locations.InstallDirectory,
                    _brand.ApplicationId,
                    command.StartMenuShortcut,
                    command.DesktopShortcut);
            }
        }
        catch
        {
            this.Restore(backup);
            throw;
        }
    }

    private void RemoveEarlierMsi()
    {
        string? setupProduct = _products.GetSetupProductCode(_brand.Slug);
        foreach (string product in _products.FindRelated(MsiIdentity.UpgradeCode(_brand.Slug)))
        {
            if (!string.Equals(product, setupProduct, StringComparison.OrdinalIgnoreCase))
            {
                _products.Uninstall(product);
            }
        }
    }

    // The package of a newer version brings a newer installer, which stays; otherwise the running one is kept, so that
    // an older app never takes the installer back with it.
    private void PlaceInstaller(string version)
    {
        bool newer = ReleaseVersion.TryParse(version, out ReleaseVersion offered)
            && ReleaseVersion.TryParse(_brand.BuildVersion, out ReleaseVersion own)
            && offered > own;
        if ((newer && File.Exists(_locations.InstallerPath)) || _selfPath is null || !File.Exists(_selfPath))
        {
            return;
        }

        if (!string.Equals(Path.GetFullPath(_selfPath), Path.GetFullPath(_locations.InstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(_selfPath, _locations.InstallerPath, overwrite: true);
        }
    }

    private void Restore(string backup)
    {
        if (Directory.Exists(_locations.InstallDirectory))
        {
            foreach (string entry in Directory.GetFileSystemEntries(_locations.InstallDirectory))
            {
                DirectorySwapper.Delete(entry, _deleteOnReboot);
            }
        }

        if (Directory.Exists(backup))
        {
            DirectorySwapper.MoveContents(backup, _locations.InstallDirectory);
        }

        if (Directory.Exists(_locations.InstallDirectory) && Directory.GetFileSystemEntries(_locations.InstallDirectory).Length == 0)
        {
            Directory.Delete(_locations.InstallDirectory);
        }
    }

    private void Uninstall(IProgress<InstallProgress>? progress)
    {
        progress?.Report(new InstallProgress(InstallStage.Stopping, 0.10));
        this.ClearWork();

        // A running program cannot be deleted but can be moved, so the installer steps out of the folders it removes.
        this.StepOut();
        _processes.StopProcessesInDirectory(_locations.InstallDirectory, _brand.InstallerExecutableFileName);

        progress?.Report(new InstallProgress(InstallStage.Removing, 0.40));
        _shortcuts.RemoveShortcuts(_brand.DisplayName, allUsers: true);
        _registry.RemoveMachineEntry(_brand.Slug);
        foreach (string product in _products.FindRelated(MsiIdentity.UpgradeCode(_brand.Slug)))
        {
            _products.Uninstall(product);
        }

        progress?.Report(new InstallProgress(InstallStage.Removing, 0.70));
        DirectorySwapper.Delete(_locations.InstallDirectory, _deleteOnReboot);
        DirectorySwapper.Delete(_locations.SetupDirectory, _deleteOnReboot);
        this.ClearWork();
    }

    private void StepOut()
    {
        if (_selfPath is null
            || !(InstallLocations.IsInside(_selfPath, _locations.InstallDirectory)
                || InstallLocations.IsInside(_selfPath, _locations.SetupDirectory)))
        {
            return;
        }

        string folder = Path.Combine(_locations.WorkDirectory, Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        File.Move(_selfPath, Path.Combine(folder, Path.GetFileName(_selfPath)));
    }

    // Leftovers that are still in use, such as an installer that moved its own image here, go at the next restart.
    private void ClearWork() => DirectorySwapper.Delete(_locations.WorkDirectory, _deleteOnReboot);
}
