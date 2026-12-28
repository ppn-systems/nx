// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.Setup;

/// <summary>Deterministic filesystem and registry paths for per-user brand installation.</summary>
public static class InstallLayout
{
    /// <summary>Per-user installation root under <c>%LocalAppData%\Programs\&lt;AssemblyName&gt;</c>.</summary>
    public static string GetDefaultInstallDirectory(string assemblyName)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Programs", assemblyName);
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
    public static string GetSetupMutexName(string brandSlug) => $@"Local\PPNSystems.Setup.{brandSlug}";

    /// <summary>HKCU Uninstall subkey path for Add/Remove Programs.</summary>
    public static string GetUninstallRegistryKeyPath(string brandSlug) =>
        $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PPNSystems.{brandSlug}";

    /// <summary>Start Menu shortcut path for the installed brand.</summary>
    public static string GetStartMenuShortcutPath(string displayName)
    {
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programs, displayName, $"{displayName}.lnk");
    }

    /// <summary>Desktop shortcut path for the installed brand.</summary>
    public static string GetDesktopShortcutPath(string displayName)
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(desktop, $"{displayName}.lnk");
    }

    /// <summary>Encrypted local user data root that uninstall must always preserve.</summary>
    public static string GetUserDataDirectory(string storageCompany, string storageProduct)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, storageCompany, storageProduct);
    }
}
