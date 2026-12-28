// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;

namespace Nx.Setup;

/// <summary>Executes web installation, atomic staged updates with crash rollback, and clean uninstalls.</summary>
public sealed class SetupInstallerEngine
{
    private const int HealthyStartupWindowMs = 4000;
    private readonly HttpClient _httpClient;
    private readonly bool _registerOsIntegration;

    /// <summary>Initializes a new setup engine.</summary>
    public SetupInstallerEngine(HttpClient? httpClient = null, bool registerOsIntegration = true)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _registerOsIntegration = registerOsIntegration;
    }

    /// <summary>Resolves the brand release manifest, downloads and verifies the archive, and installs it.</summary>
    public async Task<string> InstallFromManifestAsync(
        SetupCommandOptions options,
        IProgress<(string Message, double Progress)>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        progress?.Report(("Checking latest release...", 0.05));
        string manifestUrl = $"{ClientBrand.ReleaseBaseUrl.TrimEnd('/')}/{ClientBrand.Slug}-latest.json";
        string manifestJson = await _httpClient.GetStringAsync(manifestUrl, cancellationToken).ConfigureAwait(false);

        if (!ReleaseManifestVerifier.TryDeserializeAndVerify(
                manifestJson,
                ClientBrand.Slug,
                ClientBrand.ReleasePublicKeySpkiBase64,
                out ReleaseChannelManifest? manifest,
                out string? error)
            || manifest is null)
        {
            throw new InvalidOperationException(error ?? "Release manifest verification failed.");
        }

        string targetKey = RuntimeInformation.OSArchitecture == Architecture.Arm64 && manifest.Artifacts.ContainsKey("win-arm64")
            ? "win-arm64"
            : "win-x64";

        if (!manifest.Artifacts.TryGetValue(targetKey, out ReleaseArtifactEntry? artifact))
        {
            throw new InvalidOperationException($"Release manifest does not contain an artifact for '{targetKey}'.");
        }

        string stagingDir = InstallLayout.GetStagingDirectory(options.InstallDir);
        _ = Directory.CreateDirectory(stagingDir);
        string stagedZipPath = Path.Combine(stagingDir, string.IsNullOrWhiteSpace(artifact.FileName) ? $"{ClientBrand.AssemblyName}-{manifest.Version}.zip" : artifact.FileName);

        progress?.Report(($"Downloading {ClientBrand.DisplayName} {manifest.Version}...", 0.15));
        await this.DownloadAndVerifyArtifactAsync(artifact, stagedZipPath, progress, cancellationToken).ConfigureAwait(false);

        progress?.Report(("Installing files...", 0.85));
        ExtractZipToInstallDir(stagedZipPath, options.InstallDir);
        string installedSetupExe = CopyCurrentSetupExecutable(options.InstallDir);

        string appExePath = Path.Combine(options.InstallDir, ClientBrand.ExecutableFileName);
        if (_registerOsIntegration)
        {
            WindowsSystemIntegration.RegisterUninstallEntry(
                ClientBrand.Slug,
                ClientBrand.DisplayName,
                ClientBrand.StorageCompany,
                manifest.Version,
                options.InstallDir,
                appExePath,
                installedSetupExe);
            WindowsSystemIntegration.CreateShortcuts(ClientBrand.DisplayName, appExePath, options.InstallDir);
        }

        TryDeleteDirectory(stagingDir);
        progress?.Report(("Installation complete.", 1.0));

        if (options.LaunchAfter && File.Exists(appExePath))
        {
            using Process? _ = LaunchApplication(appExePath);
        }

        return manifest.Version;
    }

    /// <summary>Applies an already verified staged zip archive with automatic rollback if the updated app crashes quickly.</summary>
    public async Task ApplyStagedUpdateAsync(
        SetupCommandOptions options,
        IProgress<(string Message, double Progress)>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.StagedZipPath) || !File.Exists(options.StagedZipPath))
        {
            throw new FileNotFoundException("Staged update archive was not found.", options.StagedZipPath);
        }

        if (options.WaitPid > 0)
        {
            progress?.Report(("Waiting for application to close...", 0.1));
            await WaitForProcessExitAsync(options.WaitPid, cancellationToken).ConfigureAwait(false);
        }

        string backupDir = InstallLayout.GetBackupDirectory(options.InstallDir);
        TryDeleteDirectory(backupDir);
        _ = Directory.CreateDirectory(backupDir);
        _ = Directory.CreateDirectory(options.InstallDir);

        progress?.Report(("Backing up current version...", 0.3));
        MoveCurrentFilesToBackup(options.InstallDir, backupDir);

        try
        {
            progress?.Report(("Extracting update...", 0.6));
            ExtractZipToInstallDir(options.StagedZipPath, options.InstallDir);
            string installedSetupExe = CopyCurrentSetupExecutable(options.InstallDir);

            string appExePath = Path.Combine(options.InstallDir, ClientBrand.ExecutableFileName);
            string version = string.IsNullOrWhiteSpace(options.TargetVersion) ? ClientBrand.BuildVersion : options.TargetVersion;
            if (_registerOsIntegration)
            {
                WindowsSystemIntegration.RegisterUninstallEntry(
                    ClientBrand.Slug,
                    ClientBrand.DisplayName,
                    ClientBrand.StorageCompany,
                    version,
                    options.InstallDir,
                    appExePath,
                    installedSetupExe);
            }

            if (options.LaunchAfter && File.Exists(appExePath))
            {
                progress?.Report(("Starting updated application...", 0.85));
                Process? launched = LaunchApplication(appExePath);
                if (launched is not null)
                {
                    await Task.Delay(HealthyStartupWindowMs, cancellationToken).ConfigureAwait(false);
                    if (launched.HasExited && launched.ExitCode != 0)
                    {
                        throw new InvalidOperationException($"Updated application exited immediately with code {launched.ExitCode}.");
                    }
                }
            }

            TryDeleteDirectory(backupDir);
            TryDeleteFile(options.StagedZipPath);
            progress?.Report(("Update applied.", 1.0));
        }
        catch
        {
            RestoreBackup(options.InstallDir, backupDir);
            string fallbackExe = Path.Combine(options.InstallDir, ClientBrand.ExecutableFileName);
            if (options.LaunchAfter && File.Exists(fallbackExe))
            {
                using Process? _ = LaunchApplication(fallbackExe);
            }

            throw;
        }
    }

    /// <summary>Removes installed binaries, shortcuts, and uninstall registration while preserving local encrypted user data.</summary>
    public Task UninstallAsync(
        SetupCommandOptions options,
        IProgress<(string Message, double Progress)>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(("Removing shortcuts and registration...", 0.25));

        if (_registerOsIntegration)
        {
            WindowsSystemIntegration.RemoveShortcuts(ClientBrand.DisplayName);
            WindowsSystemIntegration.RemoveUninstallEntry(ClientBrand.Slug);
        }

        progress?.Report(("Removing application files (preserving user data)...", 0.65));
        string userDataDir = Path.GetFullPath(InstallLayout.GetUserDataDirectory(ClientBrand.StorageCompany, ClientBrand.StorageProduct));
        string fullInstallDir = Path.GetFullPath(options.InstallDir);
        if (string.Equals(fullInstallDir, userDataDir, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to delete the local encrypted user data directory.");
        }

        string currentProcessPath = Environment.ProcessPath ?? string.Empty;
        bool runningFromInstallDir = !string.IsNullOrEmpty(currentProcessPath)
            && currentProcessPath.StartsWith(Path.GetFullPath(options.InstallDir), StringComparison.OrdinalIgnoreCase);

        if (Directory.Exists(options.InstallDir))
        {
            if (runningFromInstallDir && OperatingSystem.IsWindows())
            {
                ScheduleDirectoryDeletionAfterExit(options.InstallDir);
            }
            else
            {
                TryDeleteDirectory(options.InstallDir);
            }
        }

        progress?.Report(("Uninstall complete.", 1.0));
        return Task.CompletedTask;
    }

    private async Task DownloadAndVerifyArtifactAsync(
        ReleaseArtifactEntry artifact,
        string destinationPath,
        IProgress<(string Message, double Progress)>? progress,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _httpClient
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
                        double fraction = 0.15 + (0.65 * Math.Clamp((double)downloaded / totalBytes, 0d, 1d));
                        progress?.Report(($"Downloading... {(int)(fraction * 100)}%", fraction));
                    }
                }
            }
        }

        FileInfo info = new(destinationPath);
        if (info.Length != artifact.SizeBytes)
        {
            TryDeleteFile(destinationPath);
            throw new InvalidOperationException($"Downloaded archive size ({info.Length}) does not match expected size ({artifact.SizeBytes}).");
        }

        FileStream verifyStream = new(destinationPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using (verifyStream.ConfigureAwait(false))
        {
            string actualSha = await ReleaseManifestVerifier.ComputeSha256HexAsync(verifyStream, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(destinationPath);
                throw new InvalidOperationException("Downloaded archive SHA-256 verification failed.");
            }
        }
    }

    private static void ExtractZipToInstallDir(string zipPath, string installDir)
    {
        _ = Directory.CreateDirectory(installDir);
        ZipFile.ExtractToDirectory(zipPath, installDir, overwriteFiles: true);
    }

    private static string CopyCurrentSetupExecutable(string installDir)
    {
        string targetPath = Path.Combine(installDir, ClientBrand.SetupExecutableFileName);
        string? currentPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(currentPath)
            && File.Exists(currentPath)
            && !string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(currentPath, targetPath, overwrite: true);
        }

        return targetPath;
    }

    private static void MoveCurrentFilesToBackup(string installDir, string backupDir)
    {
        string stagingDir = Path.GetFullPath(InstallLayout.GetStagingDirectory(installDir));
        string fullBackupDir = Path.GetFullPath(backupDir);
        string? currentProcessPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;

        foreach (string entry in Directory.GetFileSystemEntries(installDir))
        {
            string fullEntry = Path.GetFullPath(entry);
            if (string.Equals(fullEntry, stagingDir, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullEntry, fullBackupDir, StringComparison.OrdinalIgnoreCase)
                || (currentProcessPath is not null && string.Equals(fullEntry, currentProcessPath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string name = Path.GetFileName(entry);
            string dest = Path.Combine(backupDir, name);
            if (Directory.Exists(entry))
            {
                Directory.Move(entry, dest);
            }
            else
            {
                File.Move(entry, dest, overwrite: true);
            }
        }
    }

    private static void RestoreBackup(string installDir, string backupDir)
    {
        if (!Directory.Exists(backupDir))
        {
            return;
        }

        string stagingDir = Path.GetFullPath(InstallLayout.GetStagingDirectory(installDir));
        string fullBackupDir = Path.GetFullPath(backupDir);
        foreach (string entry in Directory.GetFileSystemEntries(installDir))
        {
            string fullEntry = Path.GetFullPath(entry);
            if (string.Equals(fullEntry, stagingDir, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullEntry, fullBackupDir, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                TryDeleteDirectory(entry);
            }
            else
            {
                TryDeleteFile(entry);
            }
        }

        foreach (string entry in Directory.GetFileSystemEntries(backupDir))
        {
            string name = Path.GetFileName(entry);
            string dest = Path.Combine(installDir, name);
            if (Directory.Exists(entry))
            {
                Directory.Move(entry, dest);
            }
            else
            {
                File.Move(entry, dest, overwrite: true);
            }
        }

        TryDeleteDirectory(backupDir);
    }

    private static async Task WaitForProcessExitAsync(int pid, CancellationToken cancellationToken)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static Process? LaunchApplication(string exePath)
    {
        return Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
            UseShellExecute = true,
        });
    }

    private static void ScheduleDirectoryDeletionAfterExit(string installDir)
    {
        string escaped = installDir.Replace("\"", string.Empty, StringComparison.Ordinal);
        using Process? _ = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{escaped}\"",
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            UseShellExecute = false,
        });
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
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
