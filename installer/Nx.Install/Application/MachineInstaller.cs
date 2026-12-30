// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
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

    // Called before each entry of the installation is moved out; a test fails a move halfway with it.
    internal Action<string> Moving { get; init; } = static _ => { };

    // How the running installer's own image is moved; a test fails it, as a move to another volume does.
    internal Action<string, string> MoveImage { get; init; } = File.Move;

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

        // One elevated run at a time on the whole computer: held until the end, and only administrators can write there.
        using FileStream single = this.TakeLock();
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
            this.RemoveCarrier();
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

        // Taken before the swap: the running installer may be the very file the swap replaces.
        string? own = this.KeepOwnImage(work);

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new InstallProgress(InstallStage.Stopping, 0.84));
        if (command.WaitPid > 0)
        {
            await _processes.WaitForExitAsync(command.WaitPid, cancellationToken).ConfigureAwait(false);
        }

        _processes.StopProcessesInDirectory(_locations.InstallDirectory, _brand.InstallerExecutableFileName);

        // The last moment to cancel: from here the installation is changed, and ends new or as it was.
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new InstallProgress(InstallStage.Placing, 0.86));
        bool fresh = !_registry.HasMachineEntry(_brand.Slug);
        this.BackUp(Path.Combine(work, "aside"));

        bool removedMsi = false;
        try
        {
            // The swap would take the running image into the work folder, which would then stay until a restart.
            if (InstallLocations.IsInside(_selfPath, _locations.InstallDirectory))
            {
                this.StepAside();
            }

            List<string> earlier = this.EarlierMsiProducts();
            if (earlier.Count > 0)
            {
                progress?.Report(new InstallProgress(InstallStage.RemovingEarlier, 0.88));
                foreach (string product in earlier)
                {
                    removedMsi = true;
                    _products.Uninstall(product);
                }
            }

            progress?.Report(new InstallProgress(InstallStage.Placing, 0.90));
            DirectorySwapper.MoveContents(_locations.InstallDirectory, Path.Combine(work, "old"), this.Moving);
            DirectorySwapper.MoveContents(extracted, _locations.InstallDirectory);
            this.PlaceInstaller(version, own);

            if (tryStart is not null)
            {
                progress?.Report(new InstallProgress(InstallStage.Starting, 0.93));
                if (!await tryStart(CancellationToken.None).ConfigureAwait(false))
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
                this.SetShortcuts(command);
            }
        }
        catch
        {
            if (!DirectorySwapper.TryRestore(_locations.BackupDirectory, _locations.InstallDirectory, Path.Combine(work, "aside")))
            {
                // The copy and its marker stay: no run clears them before the files are back or replaced.
                throw new InstallFailedException(InstallFailure.NotRestored, _locations.BackupDirectory);
            }

            // The removed MSI took its shortcuts with it; the files are back, so the member gets a way to them.
            if (removedMsi && File.Exists(_locations.ApplicationPath))
            {
                this.SetShortcuts(command);
            }

            this.DropBackup();
            throw;
        }

        this.DropBackup();
    }

    // A second open of the file fails while this one is held; a power loss leaves the file, which holds nothing back.
    private FileStream TakeLock()
    {
        try
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(_locations.LockPath)!);
            return new FileStream(_locations.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InstallFailedException(InstallFailure.AlreadyRunning);
        }
    }

    // A copy that an interrupted run left is put back first; when it cannot be, it stays the copy of this run too.
    private void BackUp(string aside)
    {
        if (File.Exists(_locations.BackupMarkerPath) && Directory.Exists(_locations.BackupDirectory))
        {
            if (!DirectorySwapper.TryRestore(_locations.BackupDirectory, _locations.InstallDirectory, aside))
            {
                return;
            }

            this.DropBackup();
        }

        // Without a marker the folder is a copy that was never finished, or one that is no longer needed.
        // Never at the next restart: the new copy takes the same paths.
        DirectorySwapper.Delete(_locations.BackupDirectory, static _ => { });
        DirectorySwapper.CopyContents(_locations.InstallDirectory, _locations.BackupDirectory);
        File.WriteAllText(_locations.BackupMarkerPath, string.Empty);
    }

    // The marker goes first: a copy that is half deleted must never be put back.
    private void DropBackup()
    {
        IoRetry.Run(() => File.Delete(_locations.BackupMarkerPath));
        DirectorySwapper.Delete(_locations.BackupDirectory, static _ => { });
    }

    private List<string> EarlierMsiProducts()
    {
        // Both registry views: a 64-bit installer must not take the 32-bit MSI that placed it for an earlier product.
        string?[] setupProducts =
        [
            _products.GetSetupProductCode(_brand.Slug, otherView: false),
            _products.GetSetupProductCode(_brand.Slug, otherView: true),
        ];
        return [.. _products.FindRelated(MsiIdentity.UpgradeCode(_brand.Slug))
            .Where(product => !setupProducts.Contains(product, StringComparer.OrdinalIgnoreCase))];
    }

    private void SetShortcuts(InstallCommand command) => _shortcuts.SetShortcuts(
        _brand.DisplayName,
        _locations.ApplicationPath,
        _locations.InstallDirectory,
        _brand.ApplicationId,
        command.StartMenuShortcut,
        command.DesktopShortcut);

    // Not one that was downloaded into the member's staging folder, where other programs of the member can change it:
    // then the installer of the verified package is the one that stays.
    private string? KeepOwnImage(string work)
    {
        if (_selfPath is null || !File.Exists(_selfPath) || this.IsStagedDownload(_selfPath))
        {
            return null;
        }

        string own = Path.Combine(work, "own-installer");
        File.Copy(_selfPath, own, overwrite: true);
        return own;
    }

    // <company>/<product>/updates, of whichever account: an administrator may elevate for another one.
    private bool IsStagedDownload(string path)
    {
        DirectoryInfo? updates = new FileInfo(path).Directory;
        return string.Equals(updates?.Name, "updates", StringComparison.OrdinalIgnoreCase)
            && string.Equals(updates?.Parent?.Name, _brand.StorageProduct, StringComparison.OrdinalIgnoreCase)
            && string.Equals(updates?.Parent?.Parent?.Name, _brand.StorageCompany, StringComparison.OrdinalIgnoreCase);
    }

    // The package of a newer version brings a newer installer, which stays; otherwise the running one is kept, so that
    // an older app never takes the installer back with it.
    private void PlaceInstaller(string version, string? own)
    {
        bool newer = ReleaseVersion.TryParse(version, out ReleaseVersion offered)
            && ReleaseVersion.TryParse(_brand.BuildVersion, out ReleaseVersion running)
            && offered > running;
        if (own is not null && !(newer && File.Exists(_locations.InstallerPath)))
        {
            File.Copy(own, _locations.InstallerPath, overwrite: true);
        }
    }

    private void Uninstall(IProgress<InstallProgress>? progress)
    {
        progress?.Report(new InstallProgress(InstallStage.Stopping, 0.10));
        this.ClearWork();
        _processes.StopProcessesInDirectory(_locations.InstallDirectory, _brand.InstallerExecutableFileName);

        // Windows Installer first: when it fails, everything else is still there, the entry to try again from too.
        // Only the installer of a setup folder leaves before it, which Windows Installer is about to remove.
        progress?.Report(new InstallProgress(InstallStage.Removing, 0.30));
        if (_locations.HoldsInSetup(_selfPath))
        {
            this.StepAside();
        }

        this.UninstallProducts();

        // A running program cannot be deleted but can be moved, so the installer steps out of the folders it removes.
        if (InstallLocations.IsInside(_selfPath, _locations.InstallDirectory))
        {
            this.StepAside();
        }

        progress?.Report(new InstallProgress(InstallStage.Removing, 0.70));
        _shortcuts.RemoveShortcuts(_brand.DisplayName, allUsers: true);
        DirectorySwapper.Delete(_locations.InstallDirectory, _deleteOnReboot);
        DirectorySwapper.Delete(_locations.SetupDirectory, _deleteOnReboot);
        if (_locations.OtherSetupDirectory is { } otherSetup)
        {
            DirectorySwapper.Delete(otherSetup, _deleteOnReboot);
        }

        DirectorySwapper.Delete(_locations.BackupMarkerPath, _deleteOnReboot);
        DirectorySwapper.Delete(_locations.BackupDirectory, _deleteOnReboot);
        this.ClearWork();
        _registry.RemoveMachineEntry(_brand.Slug);
    }

    private void UninstallProducts()
    {
        foreach (string product in _products.FindRelated(MsiIdentity.UpgradeCode(_brand.Slug)))
        {
            _products.Uninstall(product);
        }
    }

    // The MSI only brought the installer, so it goes once the app is in place. Without the installer beside the app it
    // stays: nothing else could update or remove the app.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The installation has succeeded; the next successful run removes what is left.")]
    private void RemoveCarrier()
    {
        if (!File.Exists(_locations.InstallerPath))
        {
            return;
        }

        try
        {
            if (_locations.HoldsInSetup(_selfPath))
            {
                this.StepAside();
            }

            this.UninstallProducts();

            // Never at the next restart: an MSI opened before it would place the file again, at the same path.
            DirectorySwapper.Delete(_locations.SetupDirectory, static _ => { });
            if (_locations.OtherSetupDirectory is { } otherSetup)
            {
                DirectorySwapper.Delete(otherSetup, static _ => { });
            }
        }
        catch (Exception)
        {
            // The product is still registered, so the next run finds it.
        }
    }

    // A running program cannot be deleted but can be moved: out of Program Files, and into the work folder, where it
    // waits for the restart, when that move is not possible.
    private void StepAside()
    {
        if (_selfPath is null || !File.Exists(_selfPath) || this.TryPark(_selfPath))
        {
            return;
        }

        string folder = Path.Combine(_locations.WorkDirectory, Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        this.MoveImage(_selfPath, Path.Combine(folder, Path.GetFileName(_selfPath)));
    }

    // A new folder with a random name, which only administrators write to; nothing starts a file from it again.
    private bool TryPark(string image)
    {
        if (_locations.ParkingDirectory is not { } parking)
        {
            return false;
        }

        string folder = Path.Combine(parking, Guid.NewGuid().ToString("N"));
        string parked = Path.Combine(folder, Path.GetFileName(image));
        try
        {
            _ = Directory.CreateDirectory(folder);
            this.MoveImage(image, parked);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DirectorySwapper.Delete(folder, static _ => { });
            return false;
        }

        // To another volume Windows copies, and leaves a running program where it is.
        if (File.Exists(image))
        {
            DirectorySwapper.Delete(folder, static _ => { });
            return false;
        }

        // The file first: a folder is removed at the restart only when it is empty.
        _deleteOnReboot(parked);
        _deleteOnReboot(folder);
        return true;
    }

    // Leftovers that are still in use, such as an installer that moved its own image here, go at the next restart.
    private void ClearWork() => DirectorySwapper.Delete(_locations.WorkDirectory, _deleteOnReboot);
}
