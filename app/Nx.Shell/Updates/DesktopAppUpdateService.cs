// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;

namespace Nx.Shell.Updates;

/// <summary>Desktop background update checker, verifier, and staged installer launcher.</summary>
public sealed class DesktopAppUpdateService : IAppUpdateService
{
    private const int MaxDownloadAttempts = 3;

    private readonly ReleaseManifestClient _manifestClient;
    private readonly Action? _requestShutdown;
    private readonly string _installDir;
    private readonly string _stagingDir;
    private readonly Func<ProcessStartInfo, bool> _processLauncher;
    private readonly Lock _gate = new();

    private AppUpdateSnapshot _current;
    private ReleaseChannelManifest? _latestManifest;
    private ReleaseArtifactEntry? _selectedArtifact;
    private string? _stagedZipPath;
    private bool _protocolMismatch;

    /// <summary>Initializes a new desktop update service.</summary>
    public DesktopAppUpdateService(
        Action? requestShutdown = null,
        HttpClient? httpClient = null,
        string? installDirOverride = null,
        Func<ProcessStartInfo, bool>? processLauncher = null)
    {
        _requestShutdown = requestShutdown;
        _manifestClient = new ReleaseManifestClient(httpClient);
        _installDir = string.IsNullOrWhiteSpace(installDirOverride)
            ? AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : installDirOverride.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _stagingDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            ClientBrand.AssemblyName,
            ".staging");
        _processLauncher = processLauncher ?? DefaultLaunchProcess;
        _current = AppUpdateSnapshot.Initial(ClientBrand.BuildVersion);
    }

    /// <inheritdoc />
    public AppUpdateSnapshot Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <inheritdoc />
    public event Action<AppUpdateSnapshot>? SnapshotChanged;

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Update check failures must surface as status snapshots without crashing the client.")]
    public async Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        AppUpdateSnapshot previous = this.Current;
        if (previous.Status is AppUpdateStatus.Checking or AppUpdateStatus.Downloading)
        {
            return;
        }

        if (userInitiated || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed)
        {
            this.PublishSnapshot(previous with { Status = AppUpdateStatus.Checking, ErrorMessage = null });
        }

        try
        {
            (ReleaseChannelManifest? manifest, string? error) = await _manifestClient
                .FetchVerifiedManifestAsync(cancellationToken)
                .ConfigureAwait(false);
            if (manifest is null)
            {
                if (userInitiated || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed)
                {
                    this.PublishSnapshot(previous with
                    {
                        Status = userInitiated ? AppUpdateStatus.Failed : AppUpdateStatus.Idle,
                        ErrorMessage = userInitiated ? error : null,
                    });
                }

                return;
            }

            string targetKey = RuntimeInformation.OSArchitecture == Architecture.Arm64 && manifest.Artifacts.ContainsKey("win-arm64")
                ? "win-arm64"
                : "win-x64";

            if (!manifest.Artifacts.TryGetValue(targetKey, out ReleaseArtifactEntry? artifact))
            {
                this.PublishSnapshot(this.Current with
                {
                    Status = AppUpdateStatus.UpToDate,
                    AvailableVersion = null,
                    ErrorMessage = null,
                });
                return;
            }

            bool isNewer = ReleaseVersion.TryParse(manifest.Version, out ReleaseVersion remoteVersion)
                && ReleaseVersion.TryParse(ClientBrand.BuildVersion, out ReleaseVersion currentVersion)
                && remoteVersion > currentVersion;

            if (!isNewer)
            {
                this.PublishSnapshot(new AppUpdateSnapshot(
                    AppUpdateStatus.UpToDate,
                    ClientBrand.BuildVersion,
                    AvailableVersion: null,
                    manifest.ReleaseNotesUrl,
                    0d,
                    IsMandatory: false,
                    CanAutoInstall: OperatingSystem.IsWindows(),
                    ErrorMessage: null));
                return;
            }

            bool belowMinimum = !string.IsNullOrWhiteSpace(manifest.MinimumSupportedVersion)
                && ReleaseVersion.TryParse(manifest.MinimumSupportedVersion, out ReleaseVersion minVersion)
                && ReleaseVersion.TryParse(ClientBrand.BuildVersion, out ReleaseVersion localVersion)
                && localVersion < minVersion;
            bool isMandatory = _protocolMismatch || belowMinimum;

            bool alreadyStagedForVersion = false;
            lock (_gate)
            {
                alreadyStagedForVersion = previous.Status == AppUpdateStatus.ReadyToInstall
                    && string.Equals(previous.AvailableVersion, manifest.Version, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(_stagedZipPath)
                    && File.Exists(_stagedZipPath);

                _latestManifest = manifest;
                _selectedArtifact = artifact;
                if (!alreadyStagedForVersion)
                {
                    _stagedZipPath = null;
                }
            }

            if (alreadyStagedForVersion)
            {
                this.PublishSnapshot(previous with
                {
                    IsMandatory = isMandatory,
                    ErrorMessage = null,
                });
                return;
            }

            this.PublishSnapshot(new AppUpdateSnapshot(
                AppUpdateStatus.Available,
                ClientBrand.BuildVersion,
                manifest.Version,
                manifest.ReleaseNotesUrl,
                0d,
                IsMandatory: isMandatory,
                CanAutoInstall: OperatingSystem.IsWindows(),
                ErrorMessage: null));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (userInitiated || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed)
            {
                this.PublishSnapshot(previous with
                {
                    Status = userInitiated ? AppUpdateStatus.Failed : AppUpdateStatus.Idle,
                    ErrorMessage = userInitiated ? ex.Message : null,
                });
            }
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Download failures must transition the update snapshot cleanly.")]
    public async Task DownloadUpdateAsync(CancellationToken cancellationToken)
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

        this.PublishSnapshot(this.Current with
        {
            Status = AppUpdateStatus.Downloading,
            DownloadProgress = 0d,
            ErrorMessage = null,
        });

        try
        {
            _ = Directory.CreateDirectory(_stagingDir);
            string fileName = string.IsNullOrWhiteSpace(artifact.FileName)
                ? $"{ClientBrand.AssemblyName}-{manifest.Version}.zip"
                : artifact.FileName;
            string destinationPath = Path.Combine(_stagingDir, fileName);

            await this.DownloadResilientVerifiedAsync(artifact, destinationPath, reportProgress: true, cancellationToken)
                .ConfigureAwait(false);

            lock (_gate)
            {
                _stagedZipPath = destinationPath;
            }

            this.PublishSnapshot(this.Current with
            {
                Status = AppUpdateStatus.ReadyToInstall,
                DownloadProgress = 1d,
                ErrorMessage = null,
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.PublishSnapshot(this.Current with
            {
                Status = AppUpdateStatus.Failed,
                ErrorMessage = ex.Message,
            });
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Installer recovery failures must transition the update snapshot cleanly.")]
    public async Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken)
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

        string setupExe = Path.Combine(_installDir, ClientBrand.InstallerExecutableFileName);
        if (!File.Exists(setupExe))
        {
            bool recovered = await this.TryDownloadSetupExecutableAsync(manifest, setupExe, cancellationToken).ConfigureAwait(false);
            if (!recovered)
            {
                string stagedSetupExe = Path.Combine(_stagingDir, ClientBrand.InstallerExecutableFileName);
                bool recoveredInStaging = await this.TryDownloadSetupExecutableAsync(manifest, stagedSetupExe, cancellationToken).ConfigureAwait(false);
                if (!recoveredInStaging)
                {
                    this.PublishSnapshot(this.Current with
                    {
                        Status = AppUpdateStatus.Failed,
                        ErrorMessage = $"Installer '{ClientBrand.InstallerExecutableFileName}' was not found.",
                    });
                    return false;
                }

                setupExe = stagedSetupExe;
            }
        }

        int currentPid = Environment.ProcessId;
        string args = $"--apply-staged --install-dir \"{_installDir}\" --staged-zip \"{stagedZip}\" --wait-pid {currentPid} --version \"{targetVersion}\"";
        bool started = _processLauncher(new ProcessStartInfo
        {
            FileName = setupExe,
            Arguments = args,
            WorkingDirectory = _installDir,
            UseShellExecute = true,
        });

        if (started)
        {
            _requestShutdown?.Invoke();
        }

        return started;
    }

    /// <inheritdoc />
    public void NotifyProtocolVersionMismatch()
    {
        lock (_gate)
        {
            _protocolMismatch = true;
            if (_current.Status == AppUpdateStatus.Available || _current.Status == AppUpdateStatus.ReadyToInstall)
            {
                this.PublishSnapshot(_current with { IsMandatory = true });
                return;
            }
        }

        _ = this.CheckForUpdatesAsync(userInitiated: false, CancellationToken.None);
    }

    private async Task<bool> TryDownloadSetupExecutableAsync(
        ReleaseChannelManifest? manifest,
        string setupExePath,
        CancellationToken cancellationToken)
    {
        if (manifest is null)
        {
            return false;
        }

        string setupKey = RuntimeInformation.OSArchitecture == Architecture.Arm64 && manifest.Artifacts.ContainsKey("win-arm64-install")
            ? "win-arm64-install"
            : "win-x64-install";

        if (!manifest.Artifacts.TryGetValue(setupKey, out ReleaseArtifactEntry? setupArtifact))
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

            await this.DownloadResilientVerifiedAsync(setupArtifact, setupExePath, reportProgress: false, cancellationToken)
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

    private async Task DownloadResilientVerifiedAsync(
        ReleaseArtifactEntry artifact,
        string destinationPath,
        bool reportProgress,
        CancellationToken cancellationToken)
    {
        string partPath = destinationPath + ".part";
        Exception? lastFailure = null;

        for (int attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
        {
            try
            {
                await this.DownloadAttemptAsync(artifact, partPath, reportProgress, cancellationToken).ConfigureAwait(false);
                lastFailure = null;
                break;
            }
            catch (Exception ex) when (attempt < MaxDownloadAttempts && (ex is HttpRequestException or IOException))
            {
                lastFailure = ex;
                await Task.Delay(400 * attempt, cancellationToken).ConfigureAwait(false);
            }
        }

        if (lastFailure is not null)
        {
            throw lastFailure;
        }

        FileInfo info = new(partPath);
        if (info.Length != artifact.SizeBytes)
        {
            TryDeleteFile(partPath);
            throw new InvalidOperationException("Downloaded update archive size mismatch.");
        }

        FileStream verifyStream = new(partPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using (verifyStream.ConfigureAwait(false))
        {
            string actualSha = await ReleaseManifestVerifier.ComputeSha256HexAsync(verifyStream, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(partPath);
                throw new InvalidOperationException("Downloaded update archive SHA-256 verification failed.");
            }
        }

        File.Move(partPath, destinationPath, overwrite: true);
    }

    private async Task DownloadAttemptAsync(
        ReleaseArtifactEntry artifact,
        string partPath,
        bool reportProgress,
        CancellationToken cancellationToken)
    {
        long existingBytes = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (existingBytes > artifact.SizeBytes)
        {
            TryDeleteFile(partPath);
            existingBytes = 0;
        }

        using HttpRequestMessage request = new(HttpMethod.Get, artifact.Url);
        if (existingBytes > 0 && existingBytes < artifact.SizeBytes)
        {
            request.Headers.Range = new RangeHeaderValue(existingBytes, to: null);
        }

        using HttpResponseMessage response = await _manifestClient.HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        bool append = response.StatusCode == HttpStatusCode.PartialContent && existingBytes > 0;
        long downloaded = append ? existingBytes : 0;
        long totalBytes = artifact.SizeBytes > 0
            ? artifact.SizeBytes
            : (response.Content.Headers.ContentLength ?? 0) + downloaded;

        Stream remote = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (remote.ConfigureAwait(false))
        {
            FileMode mode = append ? FileMode.Append : FileMode.Create;
            FileStream local = new(partPath, mode, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await using (local.ConfigureAwait(false))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await remote.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    downloaded += read;
                    if (reportProgress && totalBytes > 0)
                    {
                        double progress = Math.Clamp((double)downloaded / totalBytes, 0d, 1d);
                        this.PublishSnapshot(this.Current with
                        {
                            Status = AppUpdateStatus.Downloading,
                            DownloadProgress = progress,
                        });
                    }
                }
            }
        }
    }

    private static bool DefaultLaunchProcess(ProcessStartInfo startInfo)
    {
        using Process? started = Process.Start(startInfo);
        return started is not null;
    }

    private void PublishSnapshot(AppUpdateSnapshot snapshot)
    {
        lock (_gate)
        {
            _current = snapshot;
        }

        this.SnapshotChanged?.Invoke(snapshot);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
