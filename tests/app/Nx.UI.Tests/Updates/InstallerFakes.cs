// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.UI.Core.Updates;

namespace Nx.UI.Tests.Updates;

/// <summary>A computer for the installer: two folders under the temporary folder and Windows as recorded calls.</summary>
internal sealed class InstallerMachine : IDisposable, IReleaseCatalog, IProcessController, IUninstallRegistry, IShortcutManager, IMsiProducts, IStartupRegistrar
{
    public InstallerMachine()
    {
        this.Root = Path.Combine(Path.GetTempPath(), "nx-installer-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(this.Root);
        this.Brand = BrandInstallProfile.FromCurrentBrand() with { BuildVersion = "1.0.0" };
        this.Locations = new InstallLocations(this.Brand, Path.Combine(this.Root, "pf"), Path.Combine(this.Root, "lad"), Path.Combine(this.Root, "pf86"), Path.Combine(this.Root, "windows-temp"));
    }

    public string Root { get; }

    public BrandInstallProfile Brand { get; }

    public InstallLocations Locations { get; }

    public List<ReleasePackage> Releases { get; } = [];

    public Dictionary<string, byte[]> Archives { get; } = [];

    public List<string> Calls { get; } = [];

    public List<string> Related { get; } = [];

    public string? SetupProduct { get; set; }

    /// <summary>The product code in the registry view of the other bitness.</summary>
    public string? OtherViewSetupProduct { get; set; }

    public bool MachineEntry { get; set; }

    public bool UserEntry { get; set; }

    public bool OtherViewEntry { get; set; }

    public Action? WhenStopping { get; set; }

    /// <summary>Publishes a release whose archive holds the app and an installer of that version.</summary>
    public byte[] Publish(string version, bool prerelease = false, params (string Name, string Text)[] extra)
    {
        (string, string)[] files =
        [
            (this.Brand.ExecutableFileName, "app " + version),
            (this.Brand.InstallerExecutableFileName, "installer " + version),
            .. extra,
        ];
        byte[] zip = Zip(files);
        this.Archives[version] = zip;
        this.Releases.Add(new ReleasePackage(version, "stable", prerelease, string.Empty, new ReleaseArtifactEntry
        {
            Url = $"https://releases.example.com/{version}.zip",
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(zip)),
            SizeBytes = zip.Length,
        }));
        return zip;
    }

    public static byte[] Zip(params (string Name, string Text)[] files)
    {
        using MemoryStream memory = new();
        using (ZipArchive archive = new(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in files)
            {
                using Stream entry = archive.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return memory.ToArray();
    }

    public string Write(string relative, string text)
    {
        string path = Path.Combine(this.Root, relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>An installation as an earlier run left it.</summary>
    public void Installed(string version = "1.0.0")
    {
        _ = this.Write(this.Locations.ApplicationPath, "app " + version);
        _ = this.Write(this.Locations.InstallerPath, "installer " + version);
        _ = this.Write(Path.Combine(this.Locations.InstallDirectory, "old-only.dll"), version);
        this.MachineEntry = true;
    }

    public string[] InstalledFiles() => Directory.Exists(this.Locations.InstallDirectory)
        ? [.. Directory.GetFiles(this.Locations.InstallDirectory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetFileName(f) + "=" + File.ReadAllText(f))
            .Order(StringComparer.Ordinal)]
        : [];

    public void Dispose()
    {
        if (Directory.Exists(this.Root))
        {
            Directory.Delete(this.Root, recursive: true);
        }
    }

    public Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReleasePackage>>(this.Releases);

    public Task WaitForExitAsync(int pid, CancellationToken cancellationToken)
    {
        this.Calls.Add($"wait {pid}");
        return Task.CompletedTask;
    }

    public void StopProcessesInDirectory(string directory, string installerFileName)
    {
        this.Calls.Add($"stop {directory} but {installerFileName}");
        this.WhenStopping?.Invoke();
    }

    public Task<bool> LaunchAsync(string executablePath, bool verify, CancellationToken cancellationToken)
    {
        this.Calls.Add($"launch {executablePath} verify={verify}");
        return Task.FromResult(true);
    }

    public bool IsRunning(string executablePath) => false;

    public string? GetInstalledVersion(string brandSlug) => null;

    public bool HasMachineEntry(string brandSlug) => this.MachineEntry;

    public bool HasUserEntry(string brandSlug) => this.UserEntry;

    public bool HasOtherViewEntry(string brandSlug) => this.OtherViewEntry;

    public void Register(
        string brandSlug,
        string displayName,
        string storageCompany,
        string version,
        string installDir,
        string exePath,
        string installerExePath,
        string? defaultServerHost)
    {
        this.MachineEntry = true;
        this.Calls.Add($"register {brandSlug} {version} {installDir} {exePath} {installerExePath}");
    }

    public void RemoveMachineEntry(string brandSlug) => this.Calls.Add($"remove machine entry {brandSlug}");

    public void RemoveUserEntry(string brandSlug) => this.Calls.Add($"remove user entry {brandSlug}");

    public string? GetSetupLanguage(string brandSlug) => null;

    public void SetSetupLanguage(string brandSlug, string? language) => this.Calls.Add($"setup language {language ?? "forgotten"}");

    public void SetShortcuts(string displayName, string targetExePath, string installDir, string appUserModelId, bool startMenu, bool desktop) =>
        this.Calls.Add($"shortcuts {targetExePath} menu={startMenu} desktop={desktop}");

    public void RemoveShortcuts(string displayName, bool allUsers) => this.Calls.Add($"remove shortcuts allUsers={allUsers}");

    public IReadOnlyList<string> FindRelated(Guid upgradeCode)
    {
        this.Calls.Add($"related {upgradeCode}");
        return [.. this.Related];
    }

    public string? GetSetupProductCode(string brandSlug, bool otherView) => otherView ? this.OtherViewSetupProduct : this.SetupProduct;

    public Action? WhenUninstallingMsi { get; set; }

    public void Uninstall(string productCode)
    {
        this.Calls.Add($"uninstall msi {productCode}");
        this.WhenUninstallingMsi?.Invoke();
        _ = this.Related.Remove(productCode);
    }

    public void SyncEntryIfPresent(string startupWindowsFile, string targetExePath) =>
        this.Calls.Add($"startup {startupWindowsFile} {targetExePath}");

    public void RemoveEntry(string startupWindowsFile) => this.Calls.Add($"startup removed {startupWindowsFile}");
}
