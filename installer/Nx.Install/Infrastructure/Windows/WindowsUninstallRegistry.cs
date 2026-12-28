// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using Nx.Install.Abstractions;
using Nx.Install.Domain;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>Windows Registry implementation of <see cref="IUninstallRegistry"/> supporting HKCU and HKLM.</summary>
internal sealed class WindowsUninstallRegistry : IUninstallRegistry
{
    public bool HasMachineEntry(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(InstallLayoutPolicy.GetUninstallRegistryKeyPath(brandSlug), writable: false);
        return key is not null;
    }

    public bool HasAnyEntry(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        string keyPath = InstallLayoutPolicy.GetUninstallRegistryKeyPath(brandSlug);
        using RegistryKey? hkcu = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        if (hkcu is not null)
        {
            return true;
        }

        using RegistryKey? hklm = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
        return hklm is not null;
    }

    public void Register(
        string brandSlug,
        string displayName,
        string storageCompany,
        string version,
        string installDir,
        string exePath,
        string installerExePath,
        string? defaultServerHost,
        bool machineScope)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string keyPath = InstallLayoutPolicy.GetUninstallRegistryKeyPath(brandSlug);
        bool useMachineHive = machineScope && WindowsElevationService.IsProcessElevated();
        RegistryKey root = useMachineHive ? Registry.LocalMachine : Registry.CurrentUser;
        using RegistryKey key = root.CreateSubKey(keyPath, writable: true);
        key.SetValue("DisplayName", displayName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", version, RegistryValueKind.String);
        key.SetValue("Publisher", storageCompany, RegistryValueKind.String);
        key.SetValue("DisplayIcon", exePath, RegistryValueKind.String);
        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
        key.SetValue("InstallDate", DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture), RegistryValueKind.String);
        if (!string.IsNullOrWhiteSpace(defaultServerHost))
        {
            key.SetValue("URLInfoAbout", $"https://{defaultServerHost.Trim()}", RegistryValueKind.String);
        }

        key.SetValue("UninstallString", $"\"{installerExePath}\" --uninstall --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{installerExePath}\" --uninstall --silent --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", EstimateDirectoryKilobytes(installDir), RegistryValueKind.DWord);

        if (useMachineHive)
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }

    public void Remove(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string keyPath = InstallLayoutPolicy.GetUninstallRegistryKeyPath(brandSlug);
        Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        if (WindowsElevationService.IsProcessElevated())
        {
            Registry.LocalMachine.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }

    private static int EstimateDirectoryKilobytes(string installDir)
    {
        if (!Directory.Exists(installDir))
        {
            return 0;
        }

        long totalBytes = 0;
        foreach (string file in Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories))
        {
            try
            {
                totalBytes += new FileInfo(file).Length;
            }
            catch (IOException)
            {
            }
        }

        return (int)Math.Clamp(totalBytes / 1024L, 1L, int.MaxValue);
    }
}
