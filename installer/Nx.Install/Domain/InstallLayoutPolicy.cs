// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.Install.Domain;

/// <summary>Pure domain policies governing installation paths, OS scopes, and encrypted user-data preservation.</summary>
public static class InstallLayoutPolicy
{
    /// <summary>Per-user installation root under <c>%LocalAppData%\Programs\&lt;AssemblyName&gt;</c>.</summary>
    public static string GetDefaultInstallDirectory(string assemblyName)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Programs", assemblyName);
    }

    /// <summary>Machine-wide installation root under <c>%ProgramFiles%\&lt;AssemblyName&gt;</c>.</summary>
    public static string GetMachineInstallDirectory(string assemblyName)
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrWhiteSpace(programFiles))
        {
            programFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files";
        }

        return Path.Combine(programFiles, assemblyName);
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="installDir"/> targets Windows Program Files.</summary>
    public static bool IsUnderProgramFiles(string? installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir))
        {
            return false;
        }

        // Normalize slashes before Path.GetFullPath so Windows-style paths evaluate deterministically on Linux test hosts.
        string winNormalized = installDir.Trim().Replace('/', '\\');
        if (winNormalized.StartsWith(@"C:\Program Files\", StringComparison.OrdinalIgnoreCase)
            || string.Equals(winNormalized.TrimEnd('\\'), @"C:\Program Files", StringComparison.OrdinalIgnoreCase)
            || winNormalized.StartsWith(@"C:\Program Files (x86)\", StringComparison.OrdinalIgnoreCase)
            || string.Equals(winNormalized.TrimEnd('\\'), @"C:\Program Files (x86)", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string normalizedInstall;
        try
        {
            normalizedInstall = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir.Trim()));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        string?[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];

        foreach (string? root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (string.Equals(normalizedInstall, normalizedRoot, StringComparison.OrdinalIgnoreCase)
                || normalizedInstall.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Staging directory for downloaded update archives.</summary>
    public static string GetStagingDirectory(string installDir) => Path.Combine(installDir, ".staging");

    /// <summary>Temporary extraction directory used before atomic swap.</summary>
    public static string GetExtractDirectory(string installDir) => Path.Combine(installDir, ".extract");

    /// <summary>Temporary rollback backup directory used during atomic update swaps.</summary>
    public static string GetBackupDirectory(string installDir) => Path.Combine(installDir, ".backup");

    /// <summary>Windows Startup folder batch file path for the installed brand.</summary>
    public static string GetWindowsStartupFilePath(string startupWindowsFile)
    {
        string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        return Path.Combine(startup, startupWindowsFile);
    }

    /// <summary>Single-instance named mutex for the brand's installer.</summary>
    public static string GetInstallerMutexName(string brandSlug) => $@"Local\PPNSystems.Install.{brandSlug}";

    /// <summary>Uninstall registry subkey path under HKCU or HKLM for Add/Remove Programs.</summary>
    public static string GetUninstallRegistryKeyPath(string brandSlug) =>
        $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PPNSystems.{brandSlug}";

    /// <summary>Start Menu shortcut path for the installed brand.</summary>
    public static string GetStartMenuShortcutPath(string displayName, bool allUsers = false)
    {
        string programs = Environment.GetFolderPath(
            allUsers ? Environment.SpecialFolder.CommonPrograms : Environment.SpecialFolder.Programs);
        return Path.Combine(programs, displayName, $"{displayName}.lnk");
    }

    /// <summary>Desktop shortcut path for the installed brand.</summary>
    public static string GetDesktopShortcutPath(string displayName, bool allUsers = false)
    {
        string desktop = Environment.GetFolderPath(
            allUsers ? Environment.SpecialFolder.CommonDesktopDirectory : Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(desktop, $"{displayName}.lnk");
    }

    /// <summary>Encrypted local user data root that uninstall must always preserve.</summary>
    public static string GetUserDataDirectory(string storageCompany, string storageProduct)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, storageCompany, storageProduct);
    }

    /// <summary>Enforces the domain invariant that uninstall never deletes the encrypted local user data directory.</summary>
    public static void EnsureSafeUninstallTarget(string installDir, string userDataDir)
    {
        string fullInstallDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir));
        string fullUserDataDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(userDataDir));

        if (string.Equals(fullInstallDir, fullUserDataDir, StringComparison.OrdinalIgnoreCase)
            || fullInstallDir.StartsWith(fullUserDataDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to delete the local encrypted user data directory.");
        }
    }
}
