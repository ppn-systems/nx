// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Nx.Install.Abstractions;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>Windows Registry implementation of <see cref="IUninstallRegistry"/>.</summary>
internal sealed class WindowsUninstallRegistry : IUninstallRegistry
{
    public string? GetInstalledVersion(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return ReadVersion(Registry.LocalMachine, brandSlug) ?? ReadVersion(Registry.CurrentUser, brandSlug);
    }

    public bool HasMachineEntry(string brandSlug) => OperatingSystem.IsWindows() && HasEntry(Registry.LocalMachine, brandSlug);

    public bool HasOtherViewEntry(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using RegistryKey root = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine,
            Environment.Is64BitProcess ? RegistryView.Registry32 : RegistryView.Registry64);
        return HasEntry(root, brandSlug);
    }

    public bool HasUserEntry(string brandSlug) => OperatingSystem.IsWindows() && HasEntry(Registry.CurrentUser, brandSlug);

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
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using RegistryKey key = Registry.LocalMachine.CreateSubKey(KeyPath(brandSlug), writable: true);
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

        key.SetValue("UninstallString", $"\"{installerExePath}\" --uninstall", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{installerExePath}\" --uninstall --silent", RegistryValueKind.String);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", EstimateDirectoryKilobytes(installDir), RegistryValueKind.DWord);
    }

    public void RemoveMachineEntry(string brandSlug)
    {
        if (OperatingSystem.IsWindows())
        {
            Registry.LocalMachine.DeleteSubKeyTree(KeyPath(brandSlug), throwOnMissingSubKey: false);
        }
    }

    public void RemoveUserEntry(string brandSlug)
    {
        if (OperatingSystem.IsWindows())
        {
            Registry.CurrentUser.DeleteSubKeyTree(KeyPath(brandSlug), throwOnMissingSubKey: false);
        }
    }

    public string? GetSetupLanguage(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(SetupPath(brandSlug), writable: false);
        return key?.GetValue("Language") as string;
    }

    public void SetSetupLanguage(string brandSlug, string? language)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (language is null)
        {
            Registry.CurrentUser.DeleteSubKeyTree(SetupPath(brandSlug), throwOnMissingSubKey: false);
            return;
        }

        using RegistryKey key = Registry.CurrentUser.CreateSubKey(SetupPath(brandSlug), writable: true);
        key.SetValue("Language", language, RegistryValueKind.String);
    }

    private static string SetupPath(string brandSlug) => $@"Software\PPNSystems\{brandSlug}\Setup";

    private static string KeyPath(string brandSlug) => $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PPNSystems.{brandSlug}";

    [SupportedOSPlatform("windows")]
    private static bool HasEntry(RegistryKey root, string brandSlug)
    {
        using RegistryKey? key = root.OpenSubKey(KeyPath(brandSlug), writable: false);
        return key is not null;
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadVersion(RegistryKey root, string brandSlug)
    {
        using RegistryKey? key = root.OpenSubKey(KeyPath(brandSlug), writable: false);
        return key?.GetValue("DisplayVersion") as string;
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
