// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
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
    private readonly ReleaseManifestClient _manifestClient;
    private readonly Action? _requestShutdown;
    private readonly string _installDir;
    private readonly string _stagingDir;
    private readonly Lock _gate = new();

    private AppUpdateSnapshot _current;
    private ReleaseChannelManifest? _latestManifest;
    private ReleaseArtifactEntry? _selectedArtifact;
    private string? _stagedZipPath;
    private bool _protocolMismatch;

    /// <summary>Initializes a new desktop update service.</summary>
    public DesktopAppUpdateService(Action? requestShutdown = null, HttpClient? httpClient = null)
    {
        _requestShutdown = requestShutdown;
        _manifestClient = new ReleaseManifestClient(httpClient);
        _installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _stagingDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            ClientBrand.AssemblyName,
            ".staging");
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
        this.PublishSnapshot(this.Current with { Status = AppUpdateStatus.Checking, ErrorMessage = null });

        try
        {
            (ReleaseChannelManifest? manifest, string? error) = await _manifestClient
                .FetchVerifiedManifestAsync(cancellationToken)
                .ConfigureAwait(false);
            if (manifest is null)
            {
                this.PublishSnapshot(this.Current with
                {
                    Status = userInitiated ? AppUpdateStatus.Failed : AppUpdateStatus.Idle,
                    ErrorMessage = userInitiated ? error : null,
                });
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

            lock (_gate)
            {
                _latestManifest = manifest;
                _selectedArtifact = artifact;
            }

            this.PublishSnapshot(new AppUpdateSnapshot(
                AppUpdateStatus.Available,
                ClientBrand.BuildVersion,
                manifest.Version,
                manifest.ReleaseNotesUrl,
                0d,
                IsMandatory: _protocolMismatch || belowMinimum,
                CanAutoInstall: OperatingSystem.IsWindows(),
                ErrorMessage: null));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.PublishSnapshot(this.Current with
            {
                Status = userInitiated ? AppUpdateStatus.Failed : AppUpdateStatus.Idle,
                ErrorMessage = userInitiated ? ex.Message : null,
            });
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

            using HttpResponseMessage response = await _manifestClient.HttpClient
                .GetAsync(artifact.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            _ = response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? artifact.SizeBytes;
            Stream remote = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (remote.ConfigureAwait(false))
            {
                FileStream local = new(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await using (local.ConfigureAwait(false))
                {
                    byte[] buffer = new byte[81920];
                    long downloaded = 0;
                    int read;
                    while ((read = await remote.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        downloaded += read;
                        if (totalBytes > 0)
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

            FileInfo info = new(destinationPath);
            if (info.Length != artifact.SizeBytes)
            {
                TryDeleteFile(destinationPath);
                throw new InvalidOperationException("Downloaded update archive size mismatch.");
            }

            FileStream verifyStream = new(destinationPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await using (verifyStream.ConfigureAwait(false))
            {
                string actualSha = await ReleaseManifestVerifier.ComputeSha256HexAsync(verifyStream, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(destinationPath);
                    throw new InvalidOperationException("Downloaded update archive SHA-256 verification failed.");
                }
            }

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
    public Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(false);
        }

        string? stagedZip;
        string? targetVersion;
        lock (_gate)
        {
            stagedZip = _stagedZipPath;
            targetVersion = _latestManifest?.Version;
        }

        if (string.IsNullOrWhiteSpace(stagedZip) || !File.Exists(stagedZip))
        {
            return Task.FromResult(false);
        }

        string setupExe = Path.Combine(_installDir, ClientBrand.SetupExecutableFileName);
        if (!File.Exists(setupExe))
        {
            this.PublishSnapshot(this.Current with
            {
                Status = AppUpdateStatus.Failed,
                ErrorMessage = $"Installer '{ClientBrand.SetupExecutableFileName}' was not found.",
            });
            return Task.FromResult(false);
        }

        int currentPid = Environment.ProcessId;
        string args = $"--apply-staged --install-dir \"{_installDir}\" --staged-zip \"{stagedZip}\" --wait-pid {currentPid} --version \"{targetVersion}\"";
        using Process? _ = Process.Start(new ProcessStartInfo
        {
            FileName = setupExe,
            Arguments = args,
            WorkingDirectory = _installDir,
            UseShellExecute = true,
        });

        _requestShutdown?.Invoke();
        return Task.FromResult(true);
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
