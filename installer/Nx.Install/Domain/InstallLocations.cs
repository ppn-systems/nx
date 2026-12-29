// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.Install.Domain;

/// <summary>
/// The folders of one brand. There is one install folder, under Program Files, and nothing on a command line moves it;
/// tests give other roots to the constructor.
/// </summary>
public sealed class InstallLocations
{
    /// <summary>Initializes the folders of <paramref name="brand"/> under the two given roots.</summary>
    public InstallLocations(BrandInstallProfile brand, string programFiles, string localAppData)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentException.ThrowIfNullOrWhiteSpace(programFiles);
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppData);

        this.InstallDirectory = Path.Combine(programFiles, brand.AssemblyName);
        this.SetupDirectory = Path.Combine(programFiles, brand.AssemblyName + " Setup");
        this.WorkDirectory = Path.Combine(programFiles, brand.AssemblyName + ".work");
        this.BackupDirectory = Path.Combine(programFiles, brand.AssemblyName + ".backup");
        this.BackupMarkerPath = this.BackupDirectory + ".needed";
        this.LockPath = Path.Combine(programFiles, brand.AssemblyName + ".lock");
        this.EarlierUserDirectory = Path.Combine(localAppData, "Programs", brand.AssemblyName);
        this.UserDataDirectory = Path.Combine(localAppData, brand.StorageCompany, brand.StorageProduct);
        this.ApplicationPath = Path.Combine(this.InstallDirectory, brand.ExecutableFileName);
        this.InstallerPath = Path.Combine(this.InstallDirectory, brand.InstallerExecutableFileName);
        this.SetupInstallerPath = Path.Combine(this.SetupDirectory, brand.InstallerExecutableFileName);
    }

    /// <summary>The app's folder.</summary>
    public string InstallDirectory { get; }

    /// <summary>The folder of the installer the MSI places. The swap of the app's folder never touches it.</summary>
    public string SetupDirectory { get; }

    /// <summary>Downloads, extraction and the earlier files while they are replaced. Only administrators write there.</summary>
    public string WorkDirectory { get; }

    /// <summary>A whole copy of the installation that is being replaced. No run clears it while it is needed.</summary>
    public string BackupDirectory { get; }

    /// <summary>The file that says the copy is whole and still needed: written after the copy, deleted on success.</summary>
    public string BackupMarkerPath { get; }

    /// <summary>The file one elevated run holds open, so that there is never a second one at the same time.</summary>
    public string LockPath { get; }

    /// <summary>Where earlier versions installed the app for one user.</summary>
    public string EarlierUserDirectory { get; }

    /// <summary>The member's data. It is not an install location and stays on uninstall.</summary>
    public string UserDataDirectory { get; }

    /// <summary>The installed app.</summary>
    public string ApplicationPath { get; }

    /// <summary>The installer beside the installed app.</summary>
    public string InstallerPath { get; }

    /// <summary>The installer the MSI places.</summary>
    public string SetupInstallerPath { get; }

    /// <summary>The folders of this computer, from the known folders of Windows and never from environment variables.</summary>
    public static InstallLocations Current(BrandInstallProfile brand) => new(
        brand,
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>Returns <see langword="true"/> when <paramref name="path"/> lies inside <paramref name="directory"/>.</summary>
    public static bool IsInside(string? path, string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
