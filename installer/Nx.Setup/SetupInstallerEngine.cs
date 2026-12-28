// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;

namespace Nx.Setup;

/// <summary>Structured progress update emitted by <see cref="SetupInstallerEngine"/>.</summary>
public readonly record struct SetupProgressReport(string StatusText, double Progress, string DetailText = "");

/// <summary>Executes web installation, atomic staged updates with crash rollback, and clean uninstalls.</summary>
public sealed class SetupInstallerEngine
{
    private const int HealthyStartupWindowMs = 4000;
    private const int MaxDownloadAttempts = 3;
    private readonly HttpClient _httpClient;
    private readonly bool _registerOsIntegration;

    /// <summary>Initializes a new setup engine.</summary>
    public SetupInstallerEngine(HttpClient? httpClient = null, bool registerOsIntegration = true)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _registerOsIntegration = registerOsIntegration;
    }

    /// <summary>Lists installable release options from the stable channel manifest and GitHub Releases.</summary>
    public async Task<IReadOnlyList<AvailableReleaseOption>> ListAvailableReleasesAsync(CancellationToken cancellationToken)
    {
        List<AvailableReleaseOption> results = [];
        HashSet<string> seenVersions = new(StringComparer.OrdinalIgnoreCase);

        string manifestUrl = $"{ClientBrand.ReleaseBaseUrl.TrimEnd('/')}/{ClientBrand.Slug}-latest.json";
        try
        {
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
            if (manifest.Artifacts.TryGetValue(targetKey, out ReleaseArtifactEntry? artifact))
            {
                results.Add(new AvailableReleaseOption(
                    manifest.Version,
                    manifest.Channel,
                    IsPrerelease: false,
                    manifest.ReleaseNotesUrl,
                    artifact));
                _ = seenVersions.Add(manifest.Version);
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            if (!string.IsNullOrWhiteSpace(ClientBrand.ReleasePublicKeySpkiBase64)
                || !GitHubReleaseFallback.TryBuildReleasesApiUrl(ClientBrand.ReleaseBaseUrl, out _))
            {
                throw;
            }
        }

        if (string.IsNullOrWhiteSpace(ClientBrand.ReleasePublicKeySpkiBase64)
            && GitHubReleaseFallback.TryBuildReleasesApiUrl(ClientBrand.ReleaseBaseUrl, out _))
        {
            try
            {
                IReadOnlyList<AvailableReleaseOption> apiReleases = await GitHubReleaseFallback
                    .FetchAvailableReleaseOptionsAsync(
                        _httpClient,
                        ClientBrand.ReleaseBaseUrl,
                        ClientBrand.AssemblyName,
                        RuntimeInformation.OSArchitecture,
                        cancellationToken)
                    .ConfigureAwait(false);

                foreach (AvailableReleaseOption option in apiReleases)
                {
                    if (seenVersions.Add(option.Version))
                    {
                        results.Add(option);
                    }
                }
            }
            catch (HttpRequestException) when (results.Count > 0)
            {
            }
        }

        if (results.Count == 0)
        {
            throw new BrandPackageNotFoundException($"No Windows release archive found for brand '{ClientBrand.Slug}'.");
        }

        return results;
    }

    /// <summary>Executes a user-selected <see cref="SetupInstallPlan"/>.</summary>
    public async Task<string> ExecuteInstallPlanAsync(
        SetupInstallPlan plan,
        bool launchAfter,
        IProgress<SetupProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);

        string stagingDir = InstallLayout.GetStagingDirectory(plan.InstallDir);
        _ = Directory.CreateDirectory(stagingDir);
        ReleaseArtifactEntry artifact = plan.SelectedRelease.Artifact;
        string stagedZipPath = Path.Combine(
            stagingDir,
            string.IsNullOrWhiteSpace(artifact.FileName)
                ? $"{ClientBrand.AssemblyName}-{plan.SelectedRelease.Version}.zip"
                : artifact.FileName);

        progress?.Report(new SetupProgressReport(SetupStrings.Downloading(ClientBrand.DisplayName, plan.SelectedRelease.Version), 0.15));
        await this.DownloadAndVerifyArtifactAsync(artifact, stagedZipPath, progress, cancellationToken).ConfigureAwait(false);

        progress?.Report(new SetupProgressReport(SetupStrings.StoppingRunningApp, 0.80));
        RunningProcessCloser.StopProcessesInDirectory(plan.InstallDir);

        bool machineScope = plan.MachineScope || InstallLayout.IsUnderProgramFiles(plan.InstallDir);
        await this.SwapArchiveIntoInstallDirectoryAsync(
            stagedZipPath,
            plan.InstallDir,
            plan.SelectedRelease.Version,
            plan.CreateStartMenuShortcut,
            plan.CreateDesktopShortcut,
            plan.RegisterWindowsStartup,
            machineScope,
            verifyHealthyLaunch: false,
            launchAfter,
            progress,
            cancellationToken).ConfigureAwait(false);

        TryDeleteDirectory(stagingDir);
        progress?.Report(new SetupProgressReport(SetupStrings.InstallCompleted, 1.0));
        return plan.SelectedRelease.Version;
    }

    /// <summary>Launches the installed brand executable from <paramref name="installDir"/> if present.</summary>
    public static void LaunchBrandExecutable(string installDir)
    {
        string appExePath = Path.Combine(installDir, ClientBrand.ExecutableFileName);
        if (File.Exists(appExePath))
        {
            (Process? launched, bool _) = LaunchApplication(appExePath);
            launched?.Dispose();
        }
    }

    /// <summary>Resolves the brand release manifest, downloads and verifies the archive, and atomically installs it.</summary>
    public async Task<string> InstallFromManifestAsync(
        SetupCommandOptions options,
        IProgress<SetupProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        progress?.Report(new SetupProgressReport(SetupStrings.CheckingRelease, 0.05));
        IReadOnlyList<AvailableReleaseOption> available = await this.ListAvailableReleasesAsync(cancellationToken).ConfigureAwait(false);

        AvailableReleaseOption selected = available[0];
        if (!string.IsNullOrWhiteSpace(options.TargetVersion))
        {
            string normalizedTarget = options.TargetVersion.Trim().TrimStart('v', 'V');
            foreach (AvailableReleaseOption candidate in available)
            {
                if (string.Equals(candidate.Version, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    selected = candidate;
                    break;
                }
            }
        }

        SetupInstallPlan plan = new(
            options.InstallDir,
            selected,
            CreateDesktopShortcut: true,
            CreateStartMenuShortcut: true,
            RegisterWindowsStartup: false);
        return await this.ExecuteInstallPlanAsync(plan, options.LaunchAfter, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Applies an already verified staged zip archive with automatic rollback if the updated app crashes quickly.</summary>
    public async Task ApplyStagedUpdateAsync(
        SetupCommandOptions options,
        IProgress<SetupProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.StagedZipPath) || !File.Exists(options.StagedZipPath))
        {
            throw new FileNotFoundException("Staged update archive was not found.", options.StagedZipPath);
        }

        if (options.WaitPid > 0)
        {
            progress?.Report(new SetupProgressReport(SetupStrings.StoppingRunningApp, 0.1));
            await WaitForProcessExitAsync(options.WaitPid, cancellationToken).ConfigureAwait(false);
        }

        RunningProcessCloser.StopProcessesInDirectory(options.InstallDir);
        string version = string.IsNullOrWhiteSpace(options.TargetVersion) ? ClientBrand.BuildVersion : options.TargetVersion;
        bool machineScope = (OperatingSystem.IsWindows() && WindowsSystemIntegration.HasMachineUninstallEntry(ClientBrand.Slug))
            || InstallLayout.IsUnderProgramFiles(options.InstallDir);

        await this.SwapArchiveIntoInstallDirectoryAsync(
            options.StagedZipPath,
            options.InstallDir,
            version,
            createStartMenuShortcut: false,
            createDesktopShortcut: false,
            registerWindowsStartup: false,
            machineScope,
            verifyHealthyLaunch: true,
            options.LaunchAfter,
            progress,
            cancellationToken).ConfigureAwait(false);

        TryDeleteFile(options.StagedZipPath);
        progress?.Report(new SetupProgressReport(SetupStrings.UpdateApplied, 1.0));
    }

    /// <summary>Removes installed binaries, shortcuts, Startup registration, and Uninstall key while preserving encrypted user data.</summary>
    public Task UninstallAsync(
        SetupCommandOptions options,
        IProgress<SetupProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        string userDataDir = Path.GetFullPath(InstallLayout.GetUserDataDirectory(ClientBrand.StorageCompany, ClientBrand.StorageProduct));
        string fullInstallDir = Path.GetFullPath(options.InstallDir);
        if (string.Equals(fullInstallDir, userDataDir, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to delete the local encrypted user data directory.");
        }

        progress?.Report(new SetupProgressReport(SetupStrings.StoppingRunningApp, 0.15));
        RunningProcessCloser.StopProcessesInDirectory(options.InstallDir);

        progress?.Report(new SetupProgressReport(SetupStrings.RemovingShortcuts, 0.40));
        if (_registerOsIntegration)
        {
            WindowsSystemIntegration.RemoveShortcuts(ClientBrand.DisplayName);
            WindowsSystemIntegration.RemoveStartupEntry(ClientBrand.StartupWindowsFile);
            WindowsSystemIntegration.RemoveUninstallEntry(ClientBrand.Slug);
        }

        progress?.Report(new SetupProgressReport(SetupStrings.RemovingFiles, 0.70));
        string? currentPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;
        string normalizedInstallDir = Path.TrimEndingDirectorySeparator(fullInstallDir) + Path.DirectorySeparatorChar;
        bool runningFromInstallDir = currentPath is not null
            && currentPath.StartsWith(normalizedInstallDir, StringComparison.OrdinalIgnoreCase);

        if (Directory.Exists(options.InstallDir))
        {
            if (runningFromInstallDir && currentPath is not null)
            {
                RunningProcessCloser.RetryIo(() =>
                {
                    foreach (string entry in Directory.GetFileSystemEntries(options.InstallDir))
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

                WindowsSystemIntegration.ScheduleDeleteOnReboot(currentPath);
                WindowsSystemIntegration.ScheduleDeleteOnReboot(options.InstallDir);
            }
            else
            {
                RunningProcessCloser.RetryIo(() =>
                {
                    if (Directory.Exists(options.InstallDir))
                    {
                        Directory.Delete(options.InstallDir, recursive: true);
                    }
                });
            }
        }

        progress?.Report(new SetupProgressReport(SetupStrings.UninstallCompleted, 1.0));
        return Task.CompletedTask;
    }

    private async Task SwapArchiveIntoInstallDirectoryAsync(
        string zipPath,
        string installDir,
        string version,
        bool createStartMenuShortcut,
        bool createDesktopShortcut,
        bool registerWindowsStartup,
        bool machineScope,
        bool verifyHealthyLaunch,
        bool launchAfter,
        IProgress<SetupProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        string extractDir = InstallLayout.GetExtractDirectory(installDir);
        string backupDir = InstallLayout.GetBackupDirectory(installDir);
        TryDeleteDirectory(extractDir);
        TryDeleteDirectory(backupDir);
        _ = Directory.CreateDirectory(installDir);

        progress?.Report(new SetupProgressReport(SetupStrings.ExtractingFiles, 0.84));
        ExtractArchiveSafely(zipPath, extractDir);

        progress?.Report(new SetupProgressReport(SetupStrings.BackingUp, 0.90));
        _ = Directory.CreateDirectory(backupDir);
        RunningProcessCloser.RetryIo(() => MoveCurrentFilesToBackup(installDir, backupDir));

        try
        {
            RunningProcessCloser.RetryIo(() => MoveExtractedFilesIntoInstallDir(extractDir, installDir));
            TryDeleteDirectory(extractDir);

            string installedSetupExe = CopyCurrentSetupExecutable(installDir);
            string appExePath = Path.Combine(installDir, ClientBrand.ExecutableFileName);
            if (_registerOsIntegration)
            {
                WindowsSystemIntegration.RegisterUninstallEntry(
                    ClientBrand.Slug,
                    ClientBrand.DisplayName,
                    ClientBrand.StorageCompany,
                    version,
                    installDir,
                    appExePath,
                    installedSetupExe,
                    ClientBrand.DefaultServerHost,
                    machineScope);
                if (registerWindowsStartup)
                {
                    WindowsSystemIntegration.SetStartupEntry(ClientBrand.StartupWindowsFile, appExePath);
                }
                else
                {
                    WindowsSystemIntegration.SyncStartupEntryIfPresent(ClientBrand.StartupWindowsFile, appExePath);
                }

                if (createStartMenuShortcut || createDesktopShortcut)
                {
                    WindowsSystemIntegration.CreateShortcuts(
                        ClientBrand.DisplayName,
                        appExePath,
                        installDir,
                        ClientBrand.ApplicationId,
                        createStartMenuShortcut,
                        createDesktopShortcut,
                        allUsers: machineScope);
                }
            }

            if (launchAfter && File.Exists(appExePath))
            {
                progress?.Report(new SetupProgressReport(SetupStrings.StartingApp, 0.96));
                (Process? launched, bool delegatedToShell) = LaunchApplication(appExePath);
                using (launched)
                {
                    if (!delegatedToShell && verifyHealthyLaunch && launched is not null)
                    {
                        await Task.Delay(HealthyStartupWindowMs, cancellationToken).ConfigureAwait(false);
                        if (launched.HasExited && launched.ExitCode != 0)
                        {
                            throw new InvalidOperationException($"Updated application exited immediately with code {launched.ExitCode}.");
                        }
                    }
                }
            }

            TryDeleteDirectory(backupDir);
        }
        catch
        {
            TryDeleteDirectory(extractDir);
            RunningProcessCloser.RetryIo(() => RestoreBackup(installDir, backupDir));
            if (verifyHealthyLaunch)
            {
                string fallbackExe = Path.Combine(installDir, ClientBrand.ExecutableFileName);
                if (launchAfter && File.Exists(fallbackExe))
                {
                    (Process? fallbackProc, bool _) = LaunchApplication(fallbackExe);
                    fallbackProc?.Dispose();
                }
            }

            throw;
        }
    }

    private async Task DownloadAndVerifyArtifactAsync(
        ReleaseArtifactEntry artifact,
        string destinationPath,
        IProgress<SetupProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        string partPath = destinationPath + ".part";
        Exception? lastFailure = null;

        for (int attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
        {
            try
            {
                await this.DownloadAttemptAsync(artifact, partPath, progress, cancellationToken).ConfigureAwait(false);
                lastFailure = null;
                break;
            }
            catch (Exception ex) when (attempt < MaxDownloadAttempts && (ex is HttpRequestException or IOException))
            {
                lastFailure = ex;
                progress?.Report(new SetupProgressReport(SetupStrings.RetryingDownload(attempt + 1, MaxDownloadAttempts), 0.15));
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
            throw new InvalidOperationException($"Downloaded archive size ({info.Length}) does not match expected size ({artifact.SizeBytes}).");
        }

        if (!string.IsNullOrWhiteSpace(artifact.Sha256))
        {
            FileStream verifyStream = new(partPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await using (verifyStream.ConfigureAwait(false))
            {
                string actualSha = await ReleaseManifestVerifier.ComputeSha256HexAsync(verifyStream, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(partPath);
                    throw new InvalidOperationException("Downloaded archive SHA-256 verification failed.");
                }
            }
        }

        File.Move(partPath, destinationPath, overwrite: true);
    }

    private async Task DownloadAttemptAsync(
        ReleaseArtifactEntry artifact,
        string partPath,
        IProgress<SetupProgressReport>? progress,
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

        using HttpResponseMessage response = await _httpClient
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
                long startTimestamp = Stopwatch.GetTimestamp();
                long sessionBytes = 0;
                int read;
                while ((read = await remote.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    downloaded += read;
                    sessionBytes += read;
                    if (totalBytes > 0)
                    {
                        double elapsedSec = Math.Max(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds, 0.05d);
                        double speedMb = sessionBytes / (1024d * 1024d) / elapsedSec;
                        double fraction = 0.15 + (0.65 * Math.Clamp((double)downloaded / totalBytes, 0d, 1d));
                        string detail = SetupStrings.DownloadDetail(
                            downloaded / (1024d * 1024d),
                            totalBytes / (1024d * 1024d),
                            speedMb);
                        progress?.Report(new SetupProgressReport(
                            SetupStrings.Downloading(ClientBrand.DisplayName, string.Empty).Trim(),
                            fraction,
                            detail));
                    }
                }
            }
        }
    }

    internal static void ExtractArchiveSafely(string zipPath, string extractDir)
    {
        _ = Directory.CreateDirectory(extractDir);
        string extractRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(extractDir)) + Path.DirectorySeparatorChar;

        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string destinationPath = Path.GetFullPath(Path.Combine(extractDir, entry.FullName));
            if (!destinationPath.StartsWith(extractRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Archive entry '{entry.FullName}' escapes target directory.");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                _ = Directory.CreateDirectory(destinationPath);
                continue;
            }

            string? parentDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                _ = Directory.CreateDirectory(parentDir);
            }

            entry.ExtractToFile(destinationPath, overwrite: true);
        }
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
        string extractDir = Path.GetFullPath(InstallLayout.GetExtractDirectory(installDir));
        string fullBackupDir = Path.GetFullPath(backupDir);
        string? currentProcessPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;

        foreach (string entry in Directory.GetFileSystemEntries(installDir))
        {
            string fullEntry = Path.GetFullPath(entry);
            if (string.Equals(fullEntry, stagingDir, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullEntry, extractDir, StringComparison.OrdinalIgnoreCase)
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

    private static void MoveExtractedFilesIntoInstallDir(string extractDir, string installDir)
    {
        foreach (string entry in Directory.GetFileSystemEntries(extractDir))
        {
            string name = Path.GetFileName(entry);
            string dest = Path.Combine(installDir, name);
            if (Directory.Exists(entry))
            {
                if (Directory.Exists(dest))
                {
                    Directory.Delete(dest, recursive: true);
                }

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
        string extractDir = Path.GetFullPath(InstallLayout.GetExtractDirectory(installDir));
        string fullBackupDir = Path.GetFullPath(backupDir);
        string? currentProcessPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;
        foreach (string entry in Directory.GetFileSystemEntries(installDir))
        {
            string fullEntry = Path.GetFullPath(entry);
            if (string.Equals(fullEntry, stagingDir, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullEntry, extractDir, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullEntry, fullBackupDir, StringComparison.OrdinalIgnoreCase)
                || (currentProcessPath is not null && string.Equals(fullEntry, currentProcessPath, StringComparison.OrdinalIgnoreCase)))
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

    private static (Process? Process, bool DelegatedToShell) LaunchApplication(string exePath)
    {
        if (OperatingSystem.IsWindows() && WindowsElevation.IsProcessElevated())
        {
            string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (File.Exists(explorerPath))
            {
                Process? shellProcess = Process.Start(new ProcessStartInfo
                {
                    FileName = explorerPath,
                    Arguments = WindowsElevation.QuoteArgument(exePath),
                    UseShellExecute = false,
                });
                shellProcess?.Dispose();
                return (null, true);
            }
        }

        Process? started = Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
            UseShellExecute = true,
        });
        return (started, false);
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
