// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Security;
using Microsoft.Win32;
using Nx.Install.Abstractions;
using Nx.Install.Domain;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>
/// <see cref="IStartupRegistrar"/> over the Run key of the Windows user, the entry the app itself writes. The command
/// file that earlier versions put into the Startup folder is removed with it.
/// </summary>
internal sealed class WindowsStartupRegistrar : IStartupRegistrar
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // As DesktopHost.TrayArgument of the app: the window stays hidden.
    private const string TrayArgument = "--tray";

    public void SetEntry(string startupWindowsFile, string targetExePath)
        => Apply(startupWindowsFile, targetExePath, onlyIfPresent: false);

    public void SyncEntryIfPresent(string startupWindowsFile, string targetExePath)
        => Apply(startupWindowsFile, targetExePath, onlyIfPresent: true);

    public void RemoveEntry(string startupWindowsFile)
        => Apply(startupWindowsFile, targetExePath: null, onlyIfPresent: true);

    // Without a target the entry is removed.
    private static void Apply(string startupWindowsFile, string? targetExePath, bool onlyIfPresent)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(startupWindowsFile))
        {
            return;
        }

        string name = Path.GetFileNameWithoutExtension(startupWindowsFile);
        string earlierFile = InstallLayoutPolicy.GetWindowsStartupFilePath(startupWindowsFile);
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (onlyIfPresent && key.GetValue(name) is null && !File.Exists(earlierFile))
            {
                return;
            }

            if (targetExePath is null)
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }
            else
            {
                key.SetValue(name, $"\"{targetExePath}\" {TrayArgument}");
            }

            File.Delete(earlierFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Starting with Windows is a convenience: failing to set it never fails an installation.
        }
    }
}
