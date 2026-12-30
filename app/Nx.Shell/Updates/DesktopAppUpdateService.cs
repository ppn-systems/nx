// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;

namespace Nx.Shell.Updates;

/// <summary>Desktop update download and staged installer launcher.</summary>
public sealed class DesktopAppUpdateService : ManifestUpdateService
{
    private static readonly Architecture s_architecture =
        ReleaseDecision.EditionArchitecture(RuntimeInformation.ProcessArchitecture, RuntimeInformation.OSArchitecture);

    private readonly Action? _requestShutdown;
    private readonly string _installDir;
    private readonly string _stagingDir;
    private readonly Func<ProcessStartInfo, bool> _processLauncher;
    private readonly TimeProvider? _timeProvider;
    private readonly Lock _gate = new();

    private ReleaseChannelManifest? _latestManifest;
    private ReleaseArtifactEntry? _selectedArtifact;
    private string? _stagedZipPath;

    /// <summary>Initializes a new desktop update service.</summary>
    public DesktopAppUpdateService(
        Action? requestShutdown = null,
        HttpClient? httpClient = null,
        string? installDirOverride = null,
        Func<ProcessStartInfo, bool>? processLauncher = null,
        TimeProvider? timeProvider = null,
        string? stagingDirOverride = null)
        : base(httpClient)
    {
        _timeProvider = timeProvider;
        _requestShutdown = requestShutdown;
        _installDir = string.IsNullOrWhiteSpace(installDirOverride)
            ? AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : installDirOverride.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _stagingDir = stagingDirOverride ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ClientBrand.StorageCompany,
            ClientBrand.StorageProduct,
            "updates");
        _processLauncher = processLauncher ?? DefaultLaunchProcess;
    }

    /// <inheritdoc />
    protected override bool CanAutoInstall => OperatingSystem.IsWindows();

    /// <inheritdoc />
    protected override ReleaseArtifactEntry? SelectArtifact(ReleaseChannelManifest manifest) =>
        ReleaseDecision.SelectWindowsArtifact(manifest, s_architecture, installer: false);

    /// <inheritdoc />
    protected override AppUpdateSnapshot Adopt(
        ReleaseChannelManifest manifest,
        ReleaseArtifactEntry artifact,
        AppUpdateSnapshot previous,
        AppUpdateSnapshot available)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(available);
        lock (_gate)
        {
            bool alreadyStagedForVersion = previous.Status == AppUpdateStatus.ReadyToInstall
                && string.Equals(previous.AvailableVersion, manifest.Version, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(_stagedZipPath)
                && File.Exists(_stagedZipPath);

            _latestManifest = manifest;
            _selectedArtifact = artifact;
            if (alreadyStagedForVersion)
            {
                return previous with { IsMandatory = available.IsMandatory, ErrorMessage = null };
            }

            _stagedZipPath = null;
            return available;
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Download failures must transition the update snapshot cleanly.")]
    public override async Task DownloadUpdateAsync(CancellationToken cancellationToken)
    {
        ReleaseChannelManifest? manifest;
        ReleaseArtifactEntry? artifact;
        lock (_gate)
        {
            manifest = _latestManifest;
            artifact = _selectedArtifact;
        }

        if (manifest is null || artifact is null)
        {
            return;
        }

        this.Publish(current => current with
        {
            Status = AppUpdateStatus.Downloading,
            DownloadProgress = 0d,
            ErrorMessage = null,
        });

        try
        {
            _ = Directory.CreateDirectory(_stagingDir);
            DeleteEarlierDownloads(_stagingDir);
            string fileName = string.IsNullOrWhiteSpace(artifact.FileName)
                ? $"{ClientBrand.AssemblyName}-{manifest.Version}.zip"
                : artifact.FileName;
            string destinationPath = Path.Combine(_stagingDir, fileName);

            await VerifiedArtifactDownloader
                .DownloadAsync(this.HttpClient, artifact, destinationPath, this.PublishProgress, onRetry: null, _timeProvider, cancellationToken)
                .ConfigureAwait(false);

            lock (_gate)
            {
                _stagedZipPath = destinationPath;
            }

            this.Publish(current => current with
            {
                Status = AppUpdateStatus.ReadyToInstall,
                DownloadProgress = 1d,
                ErrorMessage = null,
            });
        }
        catch (OperationCanceledException)
        {
            this.Publish(current => current with { Status = AppUpdateStatus.Available, DownloadProgress = 0d });
            throw;
        }
        catch (Exception ex)
        {
            this.Publish(current => current with
            {
                Status = AppUpdateStatus.Failed,
                ErrorMessage = ex.Message,
            });
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Installer recovery failures must transition the update snapshot cleanly.")]
    public override async Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        string? stagedZip;
        string? targetVersion;
        ReleaseChannelManifest? manifest;
        lock (_gate)
        {
            stagedZip = _stagedZipPath;
            manifest = _latestManifest;
            targetVersion = manifest?.Version;
        }

        if (string.IsNullOrWhiteSpace(stagedZip) || !File.Exists(stagedZip))
        {
            return false;
        }

        // Beside the app, else the copy the MSI placed: both are where only administrators write. A download into the
        // member's own folder is the last resort, and the installer does not keep that file.
        string setupExe = FindInstalledSetup(_installDir);
        if (!File.Exists(setupExe))
        {
            setupExe = Path.Combine(_stagingDir, ClientBrand.InstallerExecutableFileName);
            if (!await this.TryDownloadSetupExecutableAsync(manifest, setupExe, cancellationToken).ConfigureAwait(false))
            {
                this.Publish(current => current with
                {
                    Status = AppUpdateStatus.Failed,
                    ErrorMessage = $"Installer '{ClientBrand.InstallerExecutableFileName}' was not found.",
                });
                return false;
            }
        }

        bool started = _processLauncher(BuildApplyStartInfo(setupExe, stagedZip, Environment.ProcessId, targetVersion));

        if (started)
        {
            _requestShutdown?.Invoke();
        }

        return started;
    }

    // The installer beside the app, else the one in the MSI's folder next to the app's; the latter may not exist either.
    internal static string FindInstalledSetup(string installDir)
    {
        string beside = Path.Combine(installDir, ClientBrand.InstallerExecutableFileName);
        return File.Exists(beside)
            ? beside
            : Path.Combine(
                Path.GetDirectoryName(installDir) ?? installDir,
                ClientBrand.AssemblyName + " Setup",
                ClientBrand.InstallerExecutableFileName);
    }

    // No install folder: the installer has one place. It starts outside the folder it is about to replace.
    internal static ProcessStartInfo BuildApplyStartInfo(string setupExe, string stagedZip, int processId, string? version) => new()
    {
        FileName = setupExe,
        Arguments = string.Create(
            CultureInfo.InvariantCulture,
            $"--apply-staged --staged-zip \"{stagedZip}\" --wait-pid {processId} --version \"{version}\""),
        WorkingDirectory = Environment.SystemDirectory,
        UseShellExecute = true,
    };

    internal async Task<bool> TryDownloadSetupExecutableAsync(
        ReleaseChannelManifest? manifest,
        string setupExePath,
        CancellationToken cancellationToken)
    {
        if (manifest is null
            || ReleaseDecision.SelectWindowsArtifact(manifest, s_architecture, installer: true) is not { } setupArtifact)
        {
            return false;
        }

        try
        {
            string? dir = Path.GetDirectoryName(setupExePath);
            if (!string.IsNullOrEmpty(dir))
            {
                _ = Directory.CreateDirectory(dir);
            }

            await VerifiedArtifactDownloader
                .DownloadAsync(this.HttpClient, setupArtifact, setupExePath, onProgress: null, onRetry: null, timeProvider: null, cancellationToken)
                .ConfigureAwait(false);
            return File.Exists(setupExePath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DeleteEarlierDownloads(string directory)
    {
        foreach (string file in Directory.GetFiles(directory))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In use by an installer that still runs; the next download tries again.
            }
        }
    }

    private void PublishProgress(ArtifactDownloadProgress progress) =>
        this.Publish(current => current with
        {
            Status = AppUpdateStatus.Downloading,
            DownloadProgress = Math.Clamp((double)progress.DownloadedBytes / progress.TotalBytes, 0d, 1d),
        });

    private static bool DefaultLaunchProcess(ProcessStartInfo startInfo)
    {
        using Process? started = Process.Start(startInfo);
        return started is not null;
    }
}
