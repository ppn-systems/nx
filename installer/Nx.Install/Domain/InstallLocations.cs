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
    /// <summary>
    /// Initializes the folders of <paramref name="brand"/> under the given roots. <paramref name="otherProgramFiles"/>
    /// is the second Program Files of a 64-bit installer, where the MSI places it; a 32-bit one has none.
    /// <paramref name="temporary"/> is Windows' own temporary folder, for <see cref="ParkingDirectory"/>.
    /// </summary>
    public InstallLocations(
        BrandInstallProfile brand, string programFiles, string localAppData, string? otherProgramFiles = null, string? temporary = null)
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
        this.ParkingDirectory = temporary;
        this.EarlierUserDirectory = Path.Combine(localAppData, "Programs", brand.AssemblyName);
        this.UserDataDirectory = Path.Combine(localAppData, brand.StorageCompany, brand.StorageProduct);
        this.ApplicationPath = Path.Combine(this.InstallDirectory, brand.ExecutableFileName);
        this.InstallerPath = Path.Combine(this.InstallDirectory, brand.InstallerExecutableFileName);
        this.SetupInstallerPath = Path.Combine(this.SetupDirectory, brand.InstallerExecutableFileName);
        if (!string.IsNullOrWhiteSpace(otherProgramFiles))
        {
            this.OtherSetupDirectory = Path.Combine(otherProgramFiles, brand.AssemblyName + " Setup");
            this.OtherSetupInstallerPath = Path.Combine(this.OtherSetupDirectory, brand.InstallerExecutableFileName);
        }
    }

    /// <summary>The app's folder.</summary>
    public string InstallDirectory { get; }

    /// <summary>The folder of the installer the MSI places. The swap of the app's folder never touches it.</summary>
    public string SetupDirectory { get; }

    /// <summary>The setup folder in the other Program Files, or <see langword="null"/> for a 32-bit installer.</summary>
    public string? OtherSetupDirectory { get; }

    /// <summary>Downloads, extraction and the earlier files while they are replaced. Only administrators write there.</summary>
    public string WorkDirectory { get; }

    /// <summary>A whole copy of the installation that is being replaced. No run clears it while it is needed.</summary>
    public string BackupDirectory { get; }

    /// <summary>The file that says the copy is whole and still needed: written after the copy, deleted on success.</summary>
    public string BackupMarkerPath { get; }

    /// <summary>The file one elevated run holds open, so that there is never a second one at the same time.</summary>
    public string LockPath { get; }

    /// <summary>
    /// Where the image of a running installer goes so that no folder stays in Program Files for it, or
    /// <see langword="null"/>. Each image gets a new folder of its own there.
    /// </summary>
    public string? ParkingDirectory { get; }

    /// <summary>Where earlier versions installed the app for one user.</summary>
    public string EarlierUserDirectory { get; }

    /// <summary>The member's data. It is not an install location and stays on uninstall.</summary>
    public string UserDataDirectory { get; }

    /// <summary>The installed app.</summary>
    public string ApplicationPath { get; }

    /// <summary>The installer beside the installed app.</summary>
    public string InstallerPath { get; }

    /// <summary>The installer in <see cref="SetupDirectory"/>.</summary>
    public string SetupInstallerPath { get; }

    /// <summary>The installer in <see cref="OtherSetupDirectory"/>.</summary>
    public string? OtherSetupInstallerPath { get; }

    /// <summary>The folders of this computer, from the known folders of Windows and never from environment variables.</summary>
    public static InstallLocations Current(BrandInstallProfile brand) => new(
        brand,
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.Is64BitProcess ? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) : null,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));

    /// <summary>Whether <paramref name="path"/> is in the install folder or a setup folder, which only administrators write.</summary>
    public bool Holds(string? path) => IsInside(path, this.InstallDirectory) || this.HoldsInSetup(path);

    /// <summary>Whether <paramref name="path"/> is in a setup folder of the MSI.</summary>
    public bool HoldsInSetup(string? path) =>
        IsInside(path, this.SetupDirectory)
        || (this.OtherSetupDirectory is { } other && IsInside(path, other));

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
